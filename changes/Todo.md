# 全局待办清单（Todo）

记录在各开发任务测试中发现的、与当次任务范围无关的遗留问题与后续待办。

## CodeQL 接入构建中发现的问题（2026-12-12）

- [x] **LanguageServer 依赖存在高危漏洞告警**：运行 `dotnet build Old8Lang.sln --configuration Release --no-incremental` 时，`Old8Lang.LanguageServer` 与 `tests/Old8Lang.Tests.LanguageServer` 报 `NU1903`，涉及 `System.Text.Json 11.0.0`；公告为 [GHSA-jhxf-6qff-p2jg](https://github.com/advisories/GHSA-jhxf-6qff-p2jg) 和 [GHSA-mr7c-36pq-2g89](https://github.com/advisories/GHSA-mr7c-36pq-2g89)。需单独确认直接/传递依赖来源、受影响调用路径及兼容的修复版本，本次仅记录。
  - 处置（2026-12-12）：两个公告均影响 11.0.0、修复于 11.0.1（10.x 线 10.0.16），来源为 OmniSharp.Extensions.LanguageServer 的传递依赖。已在 `Old8Lang.LanguageServer.csproj` 显式引用 `System.Text.Json 11.0.1` 覆盖，解决方案构建 0 错误、无 NU1903，全 29 个项目 `--vulnerable` 审计为空，LanguageServer 测试 556/556 通过。见 `changes/2026-12-12-Todo分阶段治理方案/test.md §8.10`。

## VS Code 扩展依赖检查中发现的问题（2026-12-12）

- [x] **扩展测试关闭 LSP 连接时可能出现未处理的流写入错误**：Node.js 26.3.0 下运行 `npm test`，LSP 断言通过后，`exit` 通知与连接释放之间出现 `ERR_STREAM_DESTROYED`，进程退出码为 1。以 `NODE_OPTIONS=--unhandled-rejections=warn` 运行时全部测试断言通过，但仍有警告；需要检查退出通知的完成与资源释放顺序。是否受运行环境影响尚未确定。
  - 处置（2026-12-12）：`vscode-old8lang/test/run-tests.js` 在 `exit` 通知后等待服务进程真正退出（5s 超时）再释放连接，`finally` 中先 kill 未退出进程再 `dispose`；新增「重启 + 重复 dispose」用例。Node 26.3.0 下 `npm test` 退出码 0，4 个 E2E 全部 PASS，无 `ERR_STREAM_DESTROYED`。见治理方案 test.md §8.19。
- [x] **扩展开发依赖仍有 npm audit 告警**：本次更新 minimatch 和 brace-expansion 后，完整 `npm audit` 报告 18 个受影响依赖（其中 1 critical、5 high、12 moderate）；`npm audit --omit=dev` 为 0。需单独评估开发工具依赖升级及兼容性。
  - 处置（2026-12-13 批次 51，已关闭）：执行 ESLint 10 迁移——`eslint@^10.17.0`、`@typescript-eslint/{parser,eslint-plugin}@^8.75.0`，新增 `vscode-old8lang/eslint.config.mjs`（flat config，`src/**/*.ts`，typescript-eslint recommended），`lint` 脚本改为 `eslint src`。审计从 9 moderate 降到 **0/0**（含 `--omit=dev`）；`npm run lint`、`npm run compile`、扩展 E2E、`npx vsce ls` 全部通过；vsce 的 `minimatch ^11` override 保留。见 `test.md §8.85`。
  - **2026-12-12 复核**：`npm audit --omit=dev` 仍为 0；完整审计已降为 11 个 moderate、0 high/critical，根因集中在 `eslint`（8→10）、`@typescript-eslint/*`（5→8）、`@vscode/vsce`（4→3.9.1）三个开发链大版本迁移；仓库内暂未提供 ESLint 配置文件，升级后需同步迁移 flat config 并补 `npm run lint` 基线。证据见治理方案 test.md §8.25，保留未关闭。
  - 进展（2026-12-12，部分完成，不勾选）：`npm audit fix` 后降至 11 moderate，全部为 devDependencies 的 `glob`/`minimatch` 传递链；运行时依赖仍为 0，`npm run compile` 与语法/LSP E2E 通过。无兼容修复：`eslint@8.57.1` 需跨大版本升级才能修掉 `glob <=14.0.5`，但 `@typescript-eslint@5.62.0` 兼容上限为 ESLint 8；`@vscode/vsce@4.1.1` 固定 `minimatch 10.2.6`（仍在公告范围）。待上游兼容版本发布后升级复跑。见 `changes/2026-12-12-Todo分阶段治理方案/test.md §8.14`。
  - 核验（2026-12-13 批次 49，保持未关闭）：Node 26.3.0 / npm 11.16.0 下完整审计仍为 11 moderate（high/critical 0），`--omit=dev` 为 0，生产运行时仅 `vscode-languageclient@8.1.0`（minimatch ^5.1.0 不在公告范围），bundle 无暴露。`npm audit fix` 报告 no fix available，锁文件未变；受影响顶层全部为 dev（`eslint@8.57.1`、`@typescript-eslint/{parser,eslint-plugin}@5.62.0`、`@vscode/vsce@4.1.1`）。隔离验证候选 `eslint@10 + @typescript-eslint@8`（audit 0、可运行 `src`）与 vsce `overrides minimatch ^11`，均属大版本迁移，未实施；`npm run compile` 通过、`npm test` 4/4 通过，`npm run lint` 仍因仓库缺 ESLint 配置失败（既有基线缺口）。待决定是否执行 ESLint 10/flat config 迁移。
  - 处置（2026-12-13 批次 50，部分收敛，保持未关闭）：生产依赖 `npm audit --omit=dev` 仍为 0；完整审计由 11 moderate 降至 9（high/critical 0）。在 `vscode-old8lang/package.json` 增加作用域 override `{"@vscode/vsce":{"minimatch":"^11.0.13"}}`（不影响 eslint 子树与生产依赖），把 vsce 内嵌 minimatch 10.2.6 提升到 11.0.13、brace-expansion 5.0.8→5.0.12，修掉 vsce/minimatch 两条公告；`npm run compile`（800.2kb）、`npm ci --dry-run`、`npx vsce ls`（434 文件、忽略规则正常）与 4 项扩展 E2E 全部通过。剩余 9 条全部来自 `eslint@8.57.1` 的 `file-entry-cache→flat-cache→rimraf→glob@7.2.3` 链与 `@typescript-eslint@5.62.0` 对 ESLint 8 的兼容锁定，唯一修复路径是 `eslint@10.17.0` + `@typescript-eslint@8.75.0` 大版本迁移并补 flat config/lint 基线；`npm audit` 建议的 vsce 3.9.1 为降级，不采纳。证据见治理方案 `test.md §8.84`。
- [x] **扩展 DAP E2E 测试仍查旧应用路径**：`vscode-old8lang/test/run-tests.js` 的 `locateBinary` 按仓库根 `Old8Lang.App/bin/{Debug,Release}/net10.0` 查找，应用已迁到 `apps/Old8Lang.App`（提交 `d18b93ec`），DAP E2E 报无法定位 `Old8Lang.App.dll`；语法与 LSP E2E 不受影响。需把候选路径改为 `apps/Old8Lang.App`。
  - 处置（2026-12-12）：`locateBinary` 同时尝试 `apps/<项目>/bin/{Debug,Release}` 与仓库根旧路径，按存在性选择；DAP `Old8Lang.App --dap` E2E 重新通过。见治理方案 test.md §8.19。

## 阶段 4 集合验收中发现的既有缺口（2026-12-05）

- [ ] **默认档 await 条件分支偶发返回空字符串，尚未稳定复现**
  - 阶段 4 首轮默认档 `AwaitInConditional_CompilesAndExecutesCorrectly` 期望 `slow`、实际空串（其余 7,563 通过 / 3 原有 Skip）。候选关闭和最终版本各三次单项独立进程均通过，完整默认档复跑 7,564 通过 / 3 Skip。
  - 保留 `artifacts/stage4-completion/default-tests.txt`、`await-conditional-{before,after}-r*.txt` 与 `default-tests-retry.txt`；未改 async 状态机，不将偶发失败视作已修复或已证明由本次引入。
  - 2026-12-05 本次调查：新增 delay=0/1/10、每组 50 次双分支调用；原测试与新增 3 项在五轮独立进程均通过，默认档也通过。检查挂起/恢复路径未确定根因，未改 async 实现，保持未解决。日志见 `changes/2026-12-05-集合验收缺口修复/artifacts/await-repeat.txt`。
  - 2026-12-05 本次后续调查：新增持久化 DLL 受控 TaskCompletionSource 回归，两类续体策略各 200 次调用，共 400 次双分支调用，覆盖嵌套异步函数、同步完成、明确挂起恢复和线程池完成竞争。现有 delay=0/1/10 重复回归及本用例均通过；检查状态派发、字段提升及 builder 挂起/恢复路径未确定根因，未修改 async 实现，保持未解决。详见 `changes/2026-12-05-Todo既有缺口修复/test.md`。
  - 2026-12-05 本轮压力基线：新增多进程 IL 压力（同步完成 24,000 次、CPU 饱和下 delay=1 共 6,000 次、delay=10 共 2,400 次双分支调用），全部通过；本轮合计 32,400 次无失败。仍未复现，未改 async 状态机；下一步考虑在挂起/恢复边界加一次性受控插桩，或引入 GC/线程调度压力工具后再定位。证据：`changes/2026-12-05-Todo剩余六项推进/artifacts/await-*.txt`。
  - 2026-12-05 第三轮 B2：新增 `AwaitInterleavingMatrixTests`（受控 TCS 交错、故障/取消、实例隔离、探针开关一致性、静态状态机/IL 形状），并从 20 个独立进程各跑 10,000 次、共 200,000 次；历史用例 50 个独立进程与完整默认档 3 次均通过。仍未复现，未改产品代码；边界为仅 IL 后端、宿主侧被动探针、不控制系统调度/GC 时机。证据：`changes/2026-12-05-第三轮性能与确定性验证/test.md` §7。
  - 2026-12-06 第五轮阶段 4：新增 `FailureDump_InjectedHostError_WritesSourceMoveNextMetaAndEventsWithSeedAndThreadIds` 验证测试宿主故障注入时 `source.old8`/`movenext.il`/`meta.json`/`events.jsonl`（含 seed、线程 ID、IL 形状）完整落盘；固定 `O8_AWAIT_SEED=20261206` 下 `O8_AWAIT_PROBE=1`（8/8）、`O8_AWAIT_PROBE=0`（8/8）及性能档受控压力（1/1）均通过，仍未复现，未修改产品异步状态机，继续保持未解决。证据：`changes/2026-12-06-第五轮性能再验收与编译生命周期/test.md`。
  - 2026-12-06 第五轮阶段 4：在 `AwaitInterleavingMatrixTests` 新增宿主侧故障注入验证 `FailureDump_InjectedHostError_WritesSourceMoveNextMetaAndEventsWithSeedAndThreadIds`（不改产品状态机），验证 `source.old8`、`movenext.il`、`meta.json`、`events.jsonl` 与 seed/线程 ID/IL 形状落盘可用；固定 `O8_AWAIT_SEED=20261206` 在 `O8_AWAIT_PROBE=1`（8/8）与 `O8_AWAIT_PROBE=0`（8/8）下结果一致；性能压力档（1/1）通过。仍未复现历史偶发空串，未修改产品状态机，保持未解决。
  - 复检（2026-12-13 批次 49，G17 预算）：按原形态（async 函数内条件分支 `await Task.Delay(0/1/10)`，顶层 await）每形态在 `-il` 独立进程各跑 30 次，共 90 次，全部输出 `cond[fast]/cond[slow]`，空串/异常 0；`-f`/`-vm` 各 3 次全过。仍未复现，保持未勾选，证据见治理方案 `test.md §8.83`。
  - 复检（2026-12-13 批次 50）：探针 `/tmp/b50-main/await_cond.old8`（async 条件分支内 `await Task.Delay(0/10)`）在批量 49 代码基线上 `-il` 连跑 30 次全部 `cond[fast]/cond[slow]`，`-f`/`-vm` 各 1 次一致；累计批次 49/50 共 120 次 IL 运行无空串。仍未复现，保持未勾选，证据见 `test.md §8.84`。

- [ ] **IL 异步函数中「保存局部副本后 await，期间全局类实例被重绑定」触发 MoveNext NRE（2026-12-07 `??`/`?.` 快照回归探针中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 的对照探针；**不含 `??`/`?.` 同样复现**：`recv <- target; tmp <- await swap("!"); return recv.greet(tmp)`，其中 `swap` 在 await 内把全局 `target <- null`。
  - **现象**：IL 运行期在 `MoveNext` 抛 `NullReferenceException`（`Old8Exception: Object reference not set to an instance of an object.`），解释器与 VM 正常返回 `user!`。仅在全局为类实例、await 期间被重绑定、且 await 前保存了局部副本时出现；快照回归已改用 `target?.greet(await wipeTarget(...))` 形式避开该组合。
  - **影响**：IL 模式 async 中「局部持有类实例 + await 改写同名全局」不可用，属状态机字段提升/类型推断边界。
  - **待办**：复查提升字段的类型与赋值路径（是否被推断为具体类并在重绑定后保存了失效引用），补最小回归。
  - **复检（2026-12-07，G3/T04）**：G3 状态机捕获改造后重跑 `artifacts/p0/t04_async_local_snapshot.old8`，三模式仍输出 `user!` 与 `global target: null`，原 NRE **未复现**；按「未复现保留条目」规则不标已修，后续入口为该 probe。详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §9。
  - **复检（2026-12-13 批次 48）**：按本条形状重建探针 `/tmp/b48p/c/c1.old8`，`-f`/`-il`/`-vm` 均 `user! / global target: true`（探针在 await 后回读目标而非打印 null），`-il` 独立进程连跑 20 次全过，**仍未复现**；保持未勾选，证据见治理方案 `test.md §8.82`。
  - **复检（2026-12-13 批次 50）**：B2 代理按原形态重建探针（全局 `target` 实例、`swap` 内 await 后 `target <- null`），基线与修复后构建各 `-il` 连跑 20 次，均 0 非零退出、0 NRE、20/20 输出 `user! / global target: true`，**仍未复现**；保持未勾选，证据见 `test.md §8.84`。

## 弃元与变量删除开发中发现的其他问题（2026-12-07）

- [ ] **IL 在同步 lambda 中 await 时整个调用被静默跳过（T09 验证时发现）**
  - **来源**：G7/T09 验证「异步体内调用含 await 的 lambda」时发现。
  - **现象**：解释器/VM 输出 `sync:1 / final:2:2`；IL 编译成功、退出码 0，但没有任何输出，lambda 内的 await 调用点被跳过。IL 路径本次未改动，属于既有缺口。
  - **待办**：单独复现 IL 对 lambda 内 await 的编译/执行路径，确认状态机边界后再修。
  - **复检（2026-12-08，R01）**：探针 `changes/2026-12-08-Todo非偶发问题修复方案/artifacts/p0/r01_sync_lambda_await.old8` 三模式均 `sync:1 / final:2:2 / done`，`-il`/`-vm` 各重复 3 次稳定，**未复现**；按规则保持未勾选，后续入口为该探针。
  - **复检（2026-12-13 批次 48）**：按语法重建探针 `/tmp/b48p/d/d1.old8`，`-f`/`-il`/`-vm` 均 `sync:1 / final:2:2 / done`，`-il` 独立进程连跑 20 次全过，**仍未复现**；保持未勾选，证据见治理方案 `test.md §8.82`。
  - **复检（2026-12-13 批次 50）**：B2 代理重跑同形探针，基线与修复后构建各 `-il` 连跑 20 次，20/20 均为 `sync:1 / final:2:2 / done`，无静默跳过、无非零退出，**仍未复现**；保持未勾选，证据见 `test.md §8.84`。

## 空值合并与安全访问审核中发现的其他问题（2026-12-07）

- [x] **IL：带注解顶层全局重赋「非 null 的错误类型」仍不报错（R05/R06 修复后的已知限制）**
  - **来源**：`changes/2026-12-08-Todo非偶发问题修复方案/` P1/G1 修复范围说明。
  - **现象**：`x:int <- 1; x <- "hello"` 在 IL 编译/运行均不报错，而解释器与 VM 会拒绝；本组验收只覆盖 null 契约，非 null 的错误类型重赋值未处理。
  - **待办**：把 `GlobalVariableScope.Annotations` 的写入守卫从「非空」扩展到完整类型匹配，补三模式回归后勾选。
  - **处置（2026-12-12 批次 13）**：IL 无注解重赋值在写入前解析声明注解（局部 `LocalVarAnnotations` / 全局注解表），标量/字符串注解与右值静态类型不兼容时抛 `TYPE_ERROR`（与解释器同错误码与文案）；`del` 清除注解后经运行期 `IsAnnotationCleared` 放行。三模式 `x:int<-42; x<-"hello"` 均报 `TYPE_ERROR 期望 int`，`del` 后重赋字符串正常。回归 `IlBatch13OperatorSafetyTests`，见 batch13.md §2。

## R10 同步闭包修复中发现的其他问题（2026-12-08）

- [x] **解释器：内层具名函数逃逸后写回外层局部报 NAME_ERROR**
  - **来源**：`changes/2026-12-08-Todo非偶发问题修复方案/artifacts/p0/r10c_named_closure_escape.old8`（IL/VM 已由同 change 修复并通过）。
  - **最小复现**：`func makeCounter(seed: int) -> object { count <- seed; func bump() -> int { count <- count + 1; return count }; return bump }; f <- makeCounter(10); PrintLine(f())`：`-f` 在 `count <- count + 1` 处报 `NAME_ERROR 名称 'count' 未定义`；`-il`/`-vm` 输出 `11`/`12`。
  - **边界**：内层函数不逃逸、定义函数内直接调用时解释器正常（`return bump()` 场景输出 `11`）；只读捕获正常；仅「外层返回后经委托再写回」失败。
  - **待办**：解释器具名函数闭包作用域应绑定外层可写变量而非新建同名局部，与 lambda 捕获语义对齐后补三模式回归。
  - **处置（2026-12-13 批次 14）**：`VisitFuncInit` 对嵌套具名函数按 lambda 同一套闭包捕获（`CapturedScope` 快照 + 存活外层帧 `CapturedHomeManager`/`CapturedFrame`），逃逸后写回外层局部可见；每次外层调用独立捕获。回归 `InterpreterNamedClosureEscapeTests`（4 例，解释器/IL/VM 一致），探针 `/tmp/b14_named_closure*.old8` 输出 `11/12`、独立计数 `1,2|101`、直接调用 `23`、嵌套逃逸 `8,9`。

- [x] **VM：不同外层函数中的同名嵌套函数按名冲突**
  - **来源**：建 R10 正式回归 `TestFiles/*/sync_named_closure_r10.old8` 时发现（原 R10 探针函数名唯一，未覆盖此场景）。
  - **最小复现**：两个外层函数各自定义嵌套 `inner`（一个写回 `result`，一个读 `suffix`）：`-f`/`-il` 输出 `a`/`b?`，`-vm` 输出 `a`/`a`（第二次调用解析到第一个 `inner`）；若第二个 `inner` 引用自身外层形参，VM 报 `NAME_ERROR 名称 'o' 未定义`。
  - **处置（2026-12-12）**：VM 嵌套函数改为按所在外层作用域登记与解析，不再全局按名查找。回归 `VMClosureScopeRegressionTests.SameNamedNestedFunctions_ResolveInOwnOuterScope`，三模式均输出 `a`/`b?`。见治理方案 test.md §8.22。
  - **规避**：本 change 的正式回归文件已将嵌套函数改为唯一名。

- [x] **VM：lambda 捕获 `this` 后写回类私有成员报 ACCESS_VIOLATION_ERROR**
  - **来源**：把 IL 后端 `ClosureTests` 的 this 捕获行为迁入 Conformance `SYN-FN-003-N4` 时发现。
  - **最小复现**：类方法返回 `() -> { this.count <- this.count + 1; return this.count }`，`count` 为 `private`；`-f`/`-il` 输出 `1,2,2`，`-vm` 在 Execute 阶段报 `ACCESS_VIOLATION_ERROR: 无法访问类 'Counter' 的 private 成员 'count'`。
  - **处置（2026-12-12）**：VM 闭包捕获的 `this` 保留成员访问权限上下文，与解释器/IL 一致；已移除 `DEF-CONF-SYN-FN-003-N4-VM` 基线。回归 `VMClosureScopeRegressionTests.LambdaCapturingThis_KeepsPrivateMemberAccess`。见 test.md §8.22。

- [x] **VM：函数类型形参注解 `(int) -> int` 被当作默认值 lambda 拒绝编译**
  - **来源**：把 IL 后端 `ClosureTests` 的函数类型形参行为迁入 Conformance `SYN-FN-003-N5` 时发现。
  - **最小复现**：`func applyTyped(f:(int) -> int, x:int) -> int { return f(x) }`；`-f`/`-il` 输出 `14,30,15,32`，`-vm` 在 Compile 阶段报 `NotSupportedException: 虚拟机模式不支持非常量默认参数表达式: LambdaExpression`。
  - **处置（2026-12-12）**：VM 参数解析先按形参类型注解识别函数类型，再判断默认值表达式；已移除 `DEF-CONF-SYN-FN-003-N5-VM` 基线。回归 `VMClosureScopeRegressionTests.FunctionTypeParameterAnnotation_IsNotTreatedAsDefaultValue`。见 test.md §8.22。

- [x] **解释器：for-in 循环变量在闭包捕获后不按轮次独立，读到末轮值**
  - **来源**：把 VM `ClosureTests` 的 for-in 每轮捕获行为迁入 Conformance `SYN-FN-003-N9` 时发现。
  - **最小复现**：`fs <- {}; for i in [0~2] { fs.Add(() -> i) }; for f in fs { PrintLine(f()) }`：`-il`/`-vm` 输出 `0/1/2`（每轮独立绑定），`-f` 输出 `2/2/2`（所有闭包共享同一循环变量）；函数内 for-in 同样如此，而 C 风格 for 三模式均为 `0/1/2`。
  - **处置（2026-12-12）**：解释器 `ForInStatementRuntimeExtensions` 在循环子作用域上标记 `BeginIterationScope()`，循环变量改经 `SetLocal` 写入本轮绑定；同步生成器、`ILangList` 单/多标识符与 `RunDirectRange` 路径一并覆盖。探针 `f1()/f2()` 得 `1/2`，外层 `i` 保持 `99`。VM 侧同步改为每轮子作用域 + `RefreshLocalBinding`，IL 侧用循环变量遮蔽槽位。回归 `CrossModeValueSemanticsTests.ForInLoopVariable_ShadowsOuterBindingAndCapturesPerIteration`。见治理方案 test.md §8.17。
  - **说明**：`DEF-CONF-SYN-FN-003-N9-INTERPRETER` 基线待 Conformance 侧复核后移除（本批未改 Conformance 文件）。

## 复审轮（agy review）发现的其他问题（2026-12-08）

- [x] **IL：无注解动态变量经闭包写回 null 报托管 NRE / 普通重赋静默保留旧值**
  - **来源**：复审探针 `p03e_no_annot.old8` / `p03f_plain_reassign.old8`（无类型注解，不属 G1 注解契约范围）。
  - **现象**：`x <- 5; g <- () -> { x <- getNull() }; g()`：`-f`/`-vm` 接受写回（后续 `x == null` 为 true），`-il` 运行期报 `[RUNTIME_ERROR] Object reference not set...`；纯重赋 `x <- getNull()` 时 `-il` 打印 `false`（值未变成 null），另两模式 `true`。
  - **待办**：无注解动态变量在 IL 的静态槽与动态值分裂需统一（与「非 null 错误类型顶层重赋值偏宽」同属 IL 动态赋值缺口），修复后补三模式回归。
  - **2026-12-12 复检**：闭包写回变体三模式均得 `true`（未复现 NRE）；仅剩纯重赋 `y <- 5; y <- getNull(); y == null` 在 `-il` 为 `false`。根因 narrowed 到 `CompilerVisitor.SetValueToIl` 的 object→具体槽位分支：对已有 `int` 槽写动态 null 时走 `IlValueBridge.CoerceDynamic` 收敛为 `0`，而不是把槽位拓宽为 `object`；槽位迁移会影响循环内已发出的 `ldloc`，需结合预计算槽位类型处理。
  - **处置（2026-12-13 批次 39）**：`CompilerVisitor.SetValueToIl` 对预计算为值类型、右值为 `object` 的槽位不再收敛到值类型；新增 `CanWidenSlotToObject`（仅函数/脚本顶层直线代码、非循环、非异步、`BlockDepth<=1`、无非可空值类型注解）把槽位拓宽为 `object` 并保留 null，写槽前仍执行注解 null 守卫；循环/分支/switch/闭包捕获维持预计算路径。分支合并后再赋 null 不再报 `NULL_REFERENCE_ERROR`；`int` 注解重赋 null 三模式仍 `TYPE_ERROR`。
  - **证据**：`/tmp/b38/il_null.old8` 修复后三模式 `true`；重赋后 `typeof(y)` 三模式 `Null`；回归 `NullReassignmentCrossModeTests` 7 例；batch39.md、test.md §8.74。

- [x] **IL：未知类型注解的非 null 值放行**
  - **来源**：复审探针 `p04b_unknown_value.old8`。
  - **现象**：`y:NonExistentType <- 1`：`-f`/`-vm` 拒绝（期望 NonExistentType），`-il` 直接执行输出 `accepted`；null 变体（`<- null`）三模式已统一拒绝，此条仅剩非 null 值。
  - **处置（2026-12-12）**：声明赋值点新增 `TypeChecker.IsResolvableAnnotation` 结构解析（内置/容器/函数/联合/泛型/已声明类），无法解析时求值右值后抛 `TYPE_ERROR`「期望 NonExistentType」；三模式回归 `UnknownTypeAnnotation_NonNullValue_RejectedAcrossAllThreeModes`。探针 `-il` 现输出 `[TYPE_ERROR] 类型不匹配: 期望 NonExistentType，但得到 int`。

- [x] **IL：`list<int> <- null` 编译期拒绝，解释器/VM 接受**
  - **来源**：复审探针 `p04d_known_refs.old8`。
  - **现象**：`l:list<int> <- null`：`-f`/`-vm` 接受（`l == null` 为 true），`-il` 编译期报「类型注解为 list<int>,但实际值不是列表」；同类已解析引用类型 `string`/用户类在 IL 均接受 null。
  - **处置（2026-12-12）**：`isNullLiteralValue` 时跳过集合类型静态校验，列表/数组/字典注解的 `<- null` 与 string/用户类一致接受；三模式回归 `ReferenceCollectionAnnotations_AcceptNull_AcrossAllThreeModes`（`-il` 输出 `true`）。

- [x] **VM：async 函数内同步 lambda 捕获外层局部报 NAME_ERROR（待复检）**
  - **来源**：复审报告 §二 R01 核对中的顺带观察。
  - **现象**：复审称 `async func` 内同步 lambda 捕获外层局部（如 `tag <- "local"`）在 `-vm` 报 `NAME_ERROR 'tag' 未定义`；本次用两个简化变体（lambda 直接调用、await 前后混合）复检，三模式均输出 `local`，未复现。
  - **待办**：用 R01 完整变体矩阵（含 TaskCompletionSource 挂起恢复）复检；复现后按 VM 闭包捕获存储排查。
  - **处置（2026-12-13 批次 14 复检）**：按完整矩阵复检仍未复现。覆盖：lambda 直接调用、`await Task.Delay` 前创建/后调用、形参+局部混合捕获、可写捕获（两次自增 `1/2/2`）、`TaskCompletionSource` 挂起期间由 `Task.Run` 延迟置结果后再调用 lambda。探针 `/tmp/b14_async_lambda*.old8` 三模式输出 `local`/`before`/`p:inner`/`122`/`tcs` 完全一致，不新增代码。

## 第二轮复审（review.md #1–#7）发现的其他问题（2026-12-08）

- [x] **IL：`del` 形参后重绑定 `null` 仍被原形参注解拒绝**
  - **来源**：第二轮复审 #2 邻近探针 `/tmp/o8r2/r2_08_del_param.old8`（`func f(x:int) { del x; x <- getNull(); return x ?? "was-null" }`）。
  - **现象**：`-f`/`-vm` 输出 `was-null`；`-il` 抛「期望 int，但得到 null」——形参的 CLR 参数槽位仍为 `int`，`del` 的运行期清除标记只放行守卫，未加宽参数槽位。
  - **处置（2026-12-12 复检）**：当前 HEAD 三模式均输出 `was-null`，未再复现；由 P9/P10 批次的删除标志与可空槽位加宽覆盖。探针见治理方案 test.md §8.21，不新增代码。

- [x] **IL/VM：外层 `del` 后闭包写回 `null` 仍按捕获注解拒绝**
  - **来源**：`/tmp/o8r2/r2_09_del_closure.old8`（`x:int <- 5; g <- () -> { x <- getNull() }; del x; g()`）。
  - **现象**：`-f` 输出 `was-null`；`-il` 在闭包写回点、`-vm` 在调用处均报期望 int——`del` 的运行期清除状态未跨闭包捕获环境传递（显示类/LocalManager 的继承注解与 VM 捕获注解快照各自持有旧注解）。
  - **处置（2026-12-12 复检）**：当前 HEAD 探针（顶层 `x:int <- 5`、闭包写回后 `PrintLine(x == null)`）三模式均输出 `true`，未再复现；与上一批 `_capturedVarAnnotationStack`/删除标志修复相符。见治理方案 test.md §8.21。

- [x] **IL：`try/catch` 块内直接 `return` 报 CLR invalid program（既有边界）**
  - **来源**：第二轮复审 #5 附注。
  - **现象**：把「方法字段写 null」用例的 `try`/`catch` 改为块内直接 `return`，`-il` 运行期报 `Common Language Runtime detected an invalid program`；与字段守卫无关。
  - **处置（2026-12-12 复检）**：`func f() { try { return 1 } catch (e) { return 2 } }` 三模式均输出 `1`，未再复现；异常处理器内 `ret` 发射已由后续批次修复。见治理方案 test.md §8.21。

## 第三轮复审（review.md #1–#4）发现的其他问题（2026-12-08）

- [x] **IL：块作用域/闭包写回注解局部变量不做类型守卫（跨模式差异）**
  - **来源**：第三轮官方套件复查 `TestFiles/InterpreterTests/annotated_local_assignment_test.old8`（旧豁免契约）时用 `/tmp/o8r3/probe_block_assign.old8`、`/tmp/o8r3/probe_closure_assign.old8` 实测。
  - **现象**：`x:int` 后再写 `"bad"`（块作用域）与闭包写回外层 `x:int` 为 `"s"` 时，`-f`/`-vm` 在写入点抛类型不匹配；`-il` 前者放行、后者写坏槽位后在 `x.ToStr()` 处抛 `InvalidCastException`（非可捕获的 Old8Exception）。
  - **处置（2026-12-12）**：`SetValueToIl` 四条写路径（默认赋值/复合赋值/捕获/共享捕获/表达式结果）在写槽前调用 `EmitAnnotatedWriteGuard`，标量注解与静态类型不兼容时抛 `TYPE_ERROR` 且不修改槽位（`del` 清除后放行）；三模式回归 `AnnotatedLocalWriteBack_BlockAndClosure_RejectedAndKeepsValue_AcrossAllThreeModes` 与 `..._Uncaught_ThrowsTypeMismatchInAllModes`。探针 `-il` 现输出 `caught`/`caught`。
  - **遗留**：内联表达式（如 `Assert.Equal(1, testBlock())`）触发写回守卫异常时，VM 操作数栈仍可能残留一个值（既有缺陷），见本文件「VM：注解写回异常路径内联调用残留栈值」。

- [x] **VM：注解守卫异常被 catch 时污染调用方活动操作数栈（2026-12-12 已修复）**
  - **处置**：普通赋值守卫与剩余解构守卫在 `Throw` 前 `Pop` 掉 `Dup` 的工作副本，catch 展开后不再残留残值；探针 `Assert(5, thrower())` 修复前 VM 报「期望 5，但得到 bad」，修复后输出 `done`。回归 `VMAnnotatedLocalAssignmentRetainedTests.GuardCaughtInCallee_DoesNotPolluteCallerOperandStack`。证据见治理方案 test.md §8.1。
  - **来源**：第三轮 R18 xUnit 事实（`Assert.Equal(5, thrower())`、`Assert.Equal("REJECTED:10", outer())`）实测，最小探针 `/tmp/o8r3/probe_try_stack.old8`、`/tmp/o8r3/probe_try_stack3.old8`。
  - **现象**：被调函数在 `try` 内触发注解类型守卫（`x:int; x <- "bad"`）并捕获后正常返回时，VM 把抛出瞬间的操作数残值（`"bad"`/`null`）留在共享值栈上，调用方先前压入的实参被顶替：`Assert.Equal(5, thrower())` 报「期望值 'bad' 但实际为 '5'」。普通 `throw` 不触发（probe3 三模式通过），仅注解守卫抛出路径出现；-f/-il 正常。**归因（第四轮复审核对）**：HEAD 既有缺陷——旧守卫路径 `Dup → IsType → JumpIfTrue → LoadConst → Throw` 本就未在 `Throw` 前 `Pop` 栈上副本；P9/P10 把守卫扩展到全局与捕获写入后暴露面扩大，非本轮新引入。
  - **待办**：守卫抛出前平衡操作数栈（或在 catch 展开时按帧基准确截断），修复后补三模式回归；R18 事实已改写为「先取返回值再断言」以规避该无关缺陷。

- [x] **IL：方法体内嵌套具名函数（捕获 `this`）编译报 "Unable to import a global method or field from a different module"**
  - **来源**：第四轮复审 #1 邻近探针 `/tmp/o8r4/nested_fn.old8`（`class C { func run() { func inner(x: object) {...}; return inner("hi") } }`）。
  - **现象**：`-f`/`-vm` 输出 `ok` / `field:5`；`-il` 编译期抛 `InvalidOperationException: Unable to import a global method or field from a different module`（`RuntimeModuleBuilder.GetMethodTokenInternal`）。属既有 IL 限制，与形参遮蔽修复无关（同一探针的 lambda 形态三模式正常）。
  - **待办**：排查嵌套具名函数在方法体内发射时跨模块引用字段/方法的 token 生成，修复后补三模式回归。
  - **处置（2026-12-13 批次 20）**：`TryEmitNamedFunctionClosure` 准入新增「类方法体内一律闭包」与「lambda/顶层动态方法内引用 `this` 时闭包」；`GlobalVariableAnalysis.ReferencesThis` 扫描 AST（跳过嵌套 ClassInit）。探针 `/tmp/b20nested1.old8` 三模式 `ok:hi / 5`；回归 `NestedNamedFunctionThisCaptureTests`（7 例，含 `this.field` 读写、`this.bump()`、两层嵌套、lambda 内嵌、持久化 DLL）。

- [x] **IL：类方法体内嵌套具名函数捕获方法局部变量报「变量未声明」**
  - **来源**：2026-12-13 批次 20 nested-fn 代理修复 `this` 捕获时的邻近探针。
  - **现象**：`class C { func run() { y <- 5; func inner() -> int { return y }; return inner() } }` 在 `-il` 报「变量 'y' 未声明」；`-f`/`-vm` 正常（同一位置的 lambda 形态三模式正常）。
  - **影响**：批次 20 只修了捕获 `this` 的路径，该方法局部捕获形态仍不可用。
  - **待办**：`ClassInitRuntimeExtensions.DeclareMethodInternal` 未设置 `LocalManager.OwnBody`，`PreparePendingCaptureCells` 看不到同块后续赋值；补上后加三模式回归。
  - **处置（2026-12-13 批次 27）**：`DeclareMethodInternal` 创建方法 `LocalManager` 时补 `OwnBody = funcValue.BlockStatement`，闭包预扫描能看到方法体内稍后赋值的局部变量；该属性仅编译路径使用，解释器/VM 不变。探针 `/tmp/b27_t147b.old8`（实例方法）三模式均 `5`。回归 `ClassMethodNestedNamedFunctionLocalCaptureTests`（7 例：最小复现、lambda 对照、形参捕获、写回、双闭包共享、声明先于赋值、与 `this` 共存），Backends 全量 2103 通过 / 2 跳过。

- [x] **IL：类方法体内自递归嵌套具名函数仍报跨模块 token 错误**
  - **来源**：2026-12-13 批次 20 nested-fn 代理的邻近探针。
  - **现象**：类方法体内的 `func inner(n:int) { if n > 0 { return inner(n - 1) } ... }` 在 `-il` 仍抛 `Unable to import a global method or field from a different module`；`-f`/`-vm` 正常。
  - **影响**：`TryEmitNamedFunctionClosure` 对自引用直接返回 false（闭包创建时尚无自身委托可捕获）。
  - **待办**：闭包路径支持先声明后绑定的自引用槽位。
  - **处置（2026-12-13 批次 27 复测）**：批次 20 的自引用槽位已覆盖该形态；探针 `/tmp/b27_t147_153.old8` 三模式均 `7`，无需代码改动，条目作废。泛型嵌套具名函数（下一条）仍不可用。

- [x] **IL：类方法体内泛型嵌套具名函数仍报跨模块 token 错误**
  - **来源**：2026-12-13 批次 20 nested-fn 代理的邻近探针。
  - **现象**：类方法体内声明的泛型嵌套具名函数在 `-il` 抛 `Unable to import a global method or field from a different module`；`-f`/`-vm` 正常。
  - **影响**：`GenericMethodSpecializer` 生成的特化 `DynamicMethod` 被类方法直接 `Call`，未走闭包/同模块委托路径。
  - **待办**：泛型嵌套具名函数在类方法体内改走闭包路径并验证多实例化。
  - **处置（2026-12-13 批次 28）**：类方法体（动态程序集 `MethodBuilder`）调用泛型特化 `DynamicMethod` 时改为「编译期登记同签名委托 → 实参照常加载 → `Callvirt Invoke`」：隐式推断调用点在 `CompilerVisitor` 判定 `matchingMethod` 属于 `GenericSpecializations` 后桥接，显式 `f<T>(...)` 在 `GenericInstanceExpressionRuntimeExtensions` 经 `RuntimeConstantRegistry` 桥接。探针 `/tmp/b28_genericnested{,_explicit,_multi}.old8` 三模式一致（`5`/`7`/`hi:11`）。回归 `NestedGenericNamedFunctionInClassMethodTests` 6 例（隐式、显式、重复特化、int+string 多实例化、类方法内 lambda）。

- [x] **短解构 `[a, b, c] <- [1, 2]` 三模式行为不一致（原子性/const 守卫）**
  - **来源**：治理第四批核验旧数组解构路径时的探针 `/tmp/il_destruct_atomic.old8`。
  - **现象**：长度不足时 `-il` 原子失败（catch 后 `a`/`b`/`c` 均保持 `0`）；`-f` 不抛异常、静默绑定 `1,2,0`；`-vm` 抛异常但已部分写入 `1,2,0`。VM 对 const 目标同样不拒绝（见上一条）。
  - **影响**：同一源文件在三种模式下的失败语义与副作用不同，属跨模式契约缺口，非本次 IL 修复引入。
  - **待办**：确定统一契约（建议三模式均原子失败并保持原值，与 `RestDestructuringRuntime.Stage` 一致），在解释器/VM 的对齐点复用 Stage 语义，补三模式回归。
  - **处置（2026-12-13 批次 15）**：`RestDestructuringRuntime` 新增 `StageArrayFixed`/`StageTupleFixed`（先校验长度再返回任何元素），解释器先暂存后统一 `Set`，IL 元组路径新增 `EmitStagedTuplePattern`（数组路径复用既有 `Stage`），VM 新增 `__array_destructure_fixed`/`__tuple_destructure_fixed` 原生并在写回前暂存。探针：`[a,b,c] <- [1,2]` 与 `(a,b,c) <- (1,2)` 捕获后均 `1|0|0`且 const 目标 `1|0`，未捕获三模式均 `INVALID_OPERATION_ERROR`，多余元素仍忽略（`exact=5|6`）。回归 `FixedDestructuringAtomicityTests`（7 例），`SYN-COL-005-E1` 的 IL 覆写已删除。

- [x] **VM：注解写回守卫异常被同函数捕获后，内联调用仍残留操作数栈值**
  - **来源**：治理第四批 `AnnotatedLocalWriteBack_*` 回归编写时发现。
  - **现象**：`Assert.Equal(1, testBlock())` 中 `testBlock` 在 try 内触发写回守卫并 catch 后返回，VM 会把守卫抛出瞬间的残值留在调用方操作数栈上，导致 `Assert.Equal` 读到错位实参；先赋给局部变量再断言则正确（现有回归按此规避）。
  - **待办**：与「守卫抛出前平衡操作数栈」同源，按帧基准确截断或彻底移除守卫路径的残留副本，补内联调用回归。
  - **处置（2026-12-13 批次 39）**：`CallFrame` 新增 `OperandStackBase`（池化时重置），`ExecuteFrame` 记录帧入口栈深；`TryHandleExceptionInline` 与慢路径 `HandleException` 在入 catch 前调用 `TruncateOperandStackToFrameBase` 截断调用方残留再压异常；生成器与异步生成器帧基准置 0。
  - **证据**：`/tmp/o8probe/probe4.old8`（try 内返回错误类型、同函数 catch 返回，调用点 `Assert.Equal(1, badReturn())`）修复前 `-vm` ASSERTION_ERROR、修复后三模式通过；新增 `AnnotatedLocalWriteBack_InlineCallArgument_NoOperandStackResidue`（写回/返回/闭包守卫三种形态内联作两参实参）。

## 本轮最终验收中发现的测试问题（2026-12-08）

- [x] **VM 性能测试使用全进程内存净增量断言，结果受 GC 等影响（2026-12-12 已改为分配量测量）**
  - **处置**：`VMMemoryUsageTests` 辅助方法额外用 `GC.GetAllocatedBytesForCurrentThread()` 测量执行期分配，10 处「净增量 > 0」改为「分配量 > 0」；净内存仅保留宽松上界。证据见治理方案 test.md §7。

## 语法增强与性能演进方案测试中发现的问题（2026-12-08）

- [x] **`.old8` 失败用例末行 `error` 标记会先触发语法错误，运行期错误未被真正执行（2026-12-12 迁移闭环已核验）**
  - **处置**：文件桥接 `PrepareSource` 会在调用 CLI 前剥掉末行 `error` 并保留行号，manifest 错误项按 stage/errorCode/exceptionType/line 逐项断言；共享文件用例 `FILE-ERROR-001`（Parse，line 4）在三模式与 CLI 验收下通过。旧四模式脚本已退役，未重建。证据见治理方案 test.md §7。
  - **来源**：本方案执行 `TestFiles/run_*_tests.sh` 约定核对时发现。
  - **现象**：文件最后一行单写 `error` 时，解析器把它当作非法语句直接报 `SyntaxError`，测试脚本据退出码判为“预期失败”，但目标运行期错误（如类型不匹配、越界）根本没有执行到；因此 `.old8` 无法验证运行时失败路径。
  - **影响**：现有以 `error` 结尾的运行时失败用例只证明了“解析会失败”，不是真正的运行期断言；本方案的运行时错误改用 xUnit 覆盖。
  - **待办**：与测试脚本/解析器约定统一（例如专用注释标记或脚本侧期望错误码），迁移受影响用例后复跑四套脚本。

- [x] **无剩余捕获的旧数组/对象解构在 IL/VM 不检查 const，且 IL 对已定型局部写坏槽位**
  - **2026-12-12 进展**：IL 侧已修——旧 `array_destruct` 路径改为 `PrepareDestructuredTargetSlot` 槽位迁移 + `RestDestructuringRuntime.Stage` 先校验后写，定型局部（`x:int`）与垃圾值问题消失（`-il` 输出 `11`），const 目标现在抛 `TYPE_ERROR`「不能修改 const 变量 'z'」。VM 侧当时仍缺 const 守卫。
  - **处置（2026-12-12 完成）**：VM 的固定位置数组解构与对象解构别名在写入前检查 `IsReadonlyName`，命中即 `Pop` + `ThrowError("type", …)`；IL 对象解构补齐与数组路径相同的 `EmitReadonlyAssignmentGuard`。三模式现均拒绝 `c : const <- 1; [c] <- [2]` 与 `{name: c} <- person`，回归 `CrossModeDefectsRetainedTests.ConstTarget_InFixedPositionDestructuring_RejectedAcrossAllThreeModes` 与 `ConstTarget_InObjectDestructuring_RejectedAcrossAllThreeModes`。解释器侧错误码保持 `INVALID_OPERATION_ERROR`（与 `del` 只读共用 `VariateManager.CheckCanModify`），IL/VM 为 `TYPE_ERROR`，差异已由 `SYN-CTL-002-E3` 既定契约覆盖，本轮不改解释器错误码。
  - **来源**：本方案 P5 编写「const 部分写入」回归时发现：`[partialFirst, constSecond] <- [5, 6]`（无 `..rest`）走的是 P5 之前的旧解构路径（`array_destruct` Operation），与 `[a, ..tail]` 的新路径不同。
  - **现象 1**：const 目标不被拒绝。`c : const <- 1; {x: c} <- P(9)` 在 `-f` 抛异常并保留 `c=1`，`-il`/`-vm` 直接写入 `c=9`；数组形态同理（`a <- 0; c : const <- 2; [a, c] <- [5, 6]` 在 VM 写入成功）。
  - **现象 2**：IL 旧数组解构向已声明定型局部写 object 引用。`a <- 0;\nc <- 1;\n[a, c] <- [5, 6]` 在 `-il` 打印垃圾值（如 `881312`/`881336`），`-f`/`-vm` 输出 `5`/`6`；原因是旧路径 `GetOrCreateLocalVar(name, typeof(object))` 复用已有 int 槽后直接 `stloc` 对象引用。
  - **影响**：仅限无剩余捕获的旧解构；P5 的 `[a, ..tail]` 新路径三模式一致（含 const 守卫与槽位迁移）。

- [x] **新起一行以 `[` 开头的语句会被解析为上一行的索引访问**
  - **来源**：本方案编写 `[head, ..tail] <- ...` 测试时发现。
  - **现象**：上一行以表达式/赋值结束、下一行以 `[` 开头时，换行不终止表达式，`[` 被当作索引；必须在上一行补 `;` 才能开始新的解构/字面量语句。
  - **影响**：书写自然换行代码时行为反直觉；现有测试用分号规避，未改解析器。
  - **待办**：评估是否在换行 + `[` 后跟解构/字面量特征时优先断句，或至少在 Grammar 文档中明确该歧义与规避写法。
  - **处置（2026-12-13 批次 16）**：`ParseDotExpr` 的索引分支与 `PrimaryParser` 的 list-init 判定都要求 `[` 与上一 token 同行；换行后的 `[` 结束上一表达式。`p1_newline` 三模式 `5 / 4`，同行 `arr[0]` 不受影响。见 batch16.md §2。
- [x] 既有类型模式 `case n:int if ...` 的守卫绑定在解释器/VM 会写穿外层同名变量（`-f`/`-vm` 输出 5，`-il` 输出 100）；与 P4 结构模式绑定隔离同类但属既有缺陷，未在本方案修改。探针：`func typeLeak(v) { n <- 100; r <- match v { case n:int if n > 10 -> n; case _ -> n }; return r }; PrintLine(typeLeak(5))`。
  - **处置（2026-12-12）**：解释器 `MatchCaseRuntimeExtensions.MatchType` 的守卫绑定改 `SetLocal`；VM 在守卫与分支体上 `EnterScope`/`LeaveScope`，绑定槽位不再复用外层。`typeGuard(5)` 三模式均为 `100`。回归 `CrossModeValueSemanticsTests.TypeGuardAndCaseBindings_DoNotWriteThroughOuterVariables`。见治理方案 test.md §8.16。

- [x] **无类型标注的大整数乘法在 IL 模式结果与其他模式不一致**
  - **来源**：本方案 P2/P3 基准（`P2P3ScenarioCatalog`）合并多段结果时发现：`accA * 1000000000000 + accB` 在 `-il` 输出 `62252002122956856`，`-f`/`-vm` 输出 `62252062252499000`（long 溢出后的截断方式不同），改用逐场景结果后一致。
  - **现象**：未声明类型的整数运算超出 64 位或乘积溢出时，IL 后端与解释/VM 尾数的语义不同；非本方案范围。
  - **处置（2026-12-13 批次 25）**：根因是无注解 `int × int` 在 IL 走裸 `mul` 按 32 位回绕。`NumericBinaryOpHelper` 改为把两个 int 装箱后调用 `IlDynamicArithmetic.Multiply`，乘积溢出时按语言语义提升；`TypeInferenceVisitor` 的 `Star` 对 int×int 统一返回 `object`，避免 IL 栈类型不匹配。`65536 * 65536 -> 4294967296`、`2147483647 * 3 -> 6442450941`、基准形态 `62252062252499000` 三模式一致；真超 64 位（`9223372036854775807 * 2`）本就三模式一致。回归 `IntegerMultiplicationOverflowCrossModeTests` 4 例（溢出、边界、基准形态、类型化消费）。IL 减法溢出仍按 32 位回绕（`VMBatch20NumericBoundaryTests` 保留该差异断言），另记待办。见 test.md §8.60。

- [x] **VM 的 Tuple 模式绑定会写穿外层同名变量（既有缺陷）**
  - **来源**：审核报告残留风险条目（High-3 修复时要求顺带确认 TuplePattern），2026-12-08 探针复核。
  - **现象**：`func testPair(v) { a <- 100; b <- 100; r <- match v { case (a, b) -> a + b; case _ -> 0 }; return a }; PrintLine(testPair((1, 2)))` 在 `-f`/`-il` 输出 `100`，`-vm` 输出 `1`。
  - **判定**：HEAD `5449a337` 的 `BytecodeVisitor.Expressions.Conditional.cs` 已有 `GenerateTupleMatchCode` 按名 `AllocateLocal`，本次 diff 未触碰该路径；属既有缺陷，与 P4 结构模式绑定隔离同类但未扩大修改范围。
  - **处置（2026-12-12）**：测试阶段只展平暂存，变量元素先 `Pop`；命中后进入分支 `EnterScope`，由 `PublishTupleBindings` 发布绑定，离开即恢复。`tupleArm((1,2))/((1,3))` 三模式输出 `1,10`/`10,10`。回归 `CrossModeValueSemanticsTests.TupleMatchBindings_DoNotLeakOnFailedOrSuccessfulArms`。见治理方案 test.md §8.16。

- [x] **IL 模式的 match 守卫内 `await` 不支持（既有缺陷）**
  - **来源**：审核报告残留风险条目（High-4 修复时要求确认 IL 异步状态机对 MatchExpression 的兼容边界），2026-12-08 探针复核。
  - **现象**：`async func judge(v) { return match v { case n:int if await gt(n, 3) -> n; case _ -> 0 } }` 在 `-f`/`-vm` 输出 `5`，`-il` 报 `CompilerException: IL 模式暂不支持表达式内部的 await（挂起时求值栈非空）`；结构模式守卫 `case [x, .._] if await gt(x, 10)` 同样如此。match 主体位置的 `await`（`match await five() { ... }`）三模式均正常。
  - **判定**：type 模式守卫在 HEAD 即走同一 IL 守卫生成路径，说明是既有异步降级限制（守卫在非空求值栈上求值），非 P4/P5 引入。
  - **处置（2026-12-13 批次 22）**：裁决为解析期语言错误 `SYNTAX_ERROR`（守卫求值时 match 目标已在求值栈上，IL 无法降级挂起；重写守卫 CFG 成本与风险都高）。两处守卫解析（类型守卫、结构模式守卫）登记作用域深度，await 分支统一拒绝。
  - **证据**：`/tmp/b22guard.old8` 三模式同报 `SYNTAX_ERROR 语法错误：match 守卫内不支持 await...`；`AwaitPlacementCrossModeTests.AwaitInsideMatchGuardIsRejectedAtParseTimeInAllModes` 通过。

## R2-High-1 修复过程中的关联检查与 R3 修复（2026-12-08）

- [x] **IL：match 绑定遮蔽闭包捕获的同名形参时 `VisitLangId` 先查捕获导致 NPE（R3-High-1 已修复）**
  - **来源**：R2 探针 `artifacts/fixes/r2high1_closure_iso.old8`、`r2high1_closure_vb.old8`；绑定名改为 `q` 后三模式正常。
  - **现象**：`func f(v:object, px:int) { get <- () -> px; r <- match v { case [px, .._] -> px; case _ -> -1 } ... }` 在 `-il` 抛 `NullReferenceException: Object reference not set to an instance of an object.`，`-f`/`-vm` 正常；`case px -> px`（纯变量绑定）同样复现，非结构模式特有。
  - **更正**：第三轮复审认定该项直接破坏 P4/P5 的对象/列表模式契约，不再按无关既有豁免处理。
  - **修复**：`LocalManager.DetachCapturedLocal`/`RestoreCapturedLocal` + `CompilerVisitor.VisitMatchExpression` 结构模式分支编译窗口（try/finally）保存、屏蔽、恢复同名 `SharedCapturedLocals`/`CapturedLocals`。
  - **验证**：`artifacts/fixes/r3high1_closure_capture.old8`、`TestFiles/*/param_shadow.old8`、`StructuralPattern_ShadowedCapturedSymbols_RestoreCaptureMetadata_ThreeModes` 三模式通过；详见本 change `fixes.md`、`test.md §16`。

- [x] **VM：match 的纯变量/类型绑定遮蔽形参后不恢复原值（既有缺陷）**
  - **来源**：`artifacts/fixes/r2high1_vb_type_arms.old8`。
  - **现象**：`func aliasParam(v:object, px:int) { r <- match v { case px -> px }; return r.ToStr() + "," + px.ToStr() }; PrintLine(aliasParam(70, 5))` 在 `-f`/`-il` 输出 `70,5`，`-vm` 输出 `70,70`；`case px:int` 分支同样。
  - **判定**：与上文「type 模式守卫绑定在解释器/VM 写穿外层同名变量」同类；VM 绑定槽位未按分支作用域恢复，非本轮引入。
  - **处置（2026-12-12）**：变量绑定分支改为 `EnterScope` → 绑定槽位 → 结果表达式 → `LeaveScope`；`aliasParam(70,5)`、`typeNoGuard(70,5)`、`typeNoGuard([1],5)` 三模式输出 `70,5`/`70,5`/`5,5`。回归 `CrossModeValueSemanticsTests.TypeGuardAndCaseBindings_DoNotWriteThroughOuterVariables`。见治理方案 test.md §8.16。

- [x] **VM：类型模式守卫在类型不匹配时求值栈为空（既有缺陷）（2026-12-12 已修复）**
  - **处置**：`GenerateTypeMatchCode` 的类型不匹配分支补压 `false`，守卫结果路径跳过补值，外层 `JumpIfTrue` 恒有布尔可弹；探针 `judge("no")/judge(20)/judge(5)` 修复后 VM 输出 `0 20 0` 与其余模式一致。回归 `VMMatchGuardStackRetainedTests`。证据见治理方案 test.md §8.2。
  - **来源**：R2 探针 `case px:int if px > 10` 传入非 int 值。
  - **现象**：`-vm` 报 `STATE_ERROR: 求值栈为空：指令 JumpIfTrue`；`-f`/`-il` 正常。
  - **判定**：`GenerateTypeMatchCode` 守卫路径在类型不匹配时 `JumpIfFalse` 弹出布尔后跳到守卫之后，外层 `JumpIfTrue` 读空栈；`git show HEAD` 同一代码，非本次引入。
  - **待办**：类型不匹配分支补齐外层判定所需布尔值（或调整跳转目标），修复后补三模式回归。

## IL 闭包捕获与 is 窄化交互（2026-12-08 agy第五轮审核）

- [x] 不含match时，`func noMatch(x:object) -> string { get <- () -> x; if (x is int) { return (x + 2).ToStr() + "," + get().ToStr() }; return "no" }` 的 IL 捕获加载未按窄化信息拆箱，`noMatch(42)` 的算术输出错误，后半仍为42。agy独立探针确认与本任务无关，记录于语法增强change review.md §18；未顺手修复，后续需在当前版本重新复现并补回归。
  - **处置（2026-12-13 批次 48）**：`CompilerVisitor.EmitNarrowedCaptureCoercion` 在 `TryGetSharedCapturedLocal`/`TryGetCapturedLocal` 命中捕获局部后，按 `is` 窄化后的存储类型补发拆箱/装箱转换，捕获读取不再把 `object` 槽当 `int` 直接算术。探针 `/tmp/b48p/nomatch.old8` 修复前三模式 `44,42`/`857730,42`/`44,42`，修复后三模式均 `44,42`；回归 `ClosureNarrowingCrossModeTests`。

- [x] **语法增强最终性能档 ObjectRelease 内存回收断言失败（2026-12-08）（2026-12-12 已重写断言）**
  - **处置**：不再比较「GC 后读数 < 峰值 × 1.5」；改为执行前/强制完整回收后各取 `GC.GetTotalMemory(true)`，断言残留 < 1 MB，避免峰值与 GC 时机互相扰动。完整性能档 27/27 通过。证据见治理方案 test.md §7。


## 测试体系重构 P1 试点中发现的既有跨模式差异（2026-12-08）

- [x] **整数幂运算 `2 ^ 3` 返回类型三模式不一致（VM 返回 `double`，解释器/IL 返回 `int`）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P1 试点 `P1-SYN-ARITH-001`（宿主侧严格类型化观察 `ObservedValue` 检出，既有 `Assert.Equal(8.0, 2 ^ 3)` 因数值宽松相等未暴露）。
  - **现象**：`e <- 2 ^ 3` 在解释器与 IL 中为 `Int(8)`，在 VM 中为 `Double(8.0)`；`2.0 ^ 3` 三模式一致为 `Double(8.0)`。
  - **处置（2026-12-12）**：VM 幂运算对两侧整数走整数幂并返回 Int，任一侧为 double 才返回 Double。`2 ^ 3`、`2 ^ 0`、`0 ^ 0` 三模式均为 `Int`，`2.0 ^ 3` 仍为 `Double`；回归 `CrossModeValueSemanticsTests.NumericOperatorContracts_MatchAcrossAllThreeModes`。见治理方案 test.md §8.15。
  - **顺带发现（未修）**：`2 ^ -1` 在 IL 返回 `Int 0`，解释器/VM 返回 `Double 0.5`；已另记于本文件「IL 负整数幂」。 

- [x] **IL 负整数幂结果与解释器/VM 不一致**
  - **来源**：修复 `2 ^ 3` 返回类型时对照 `2 ^ -1` 探针（2026-12-12）。
  - **现象**：`2 ^ -1` 在 `-f`/`-vm` 为 `Double 0.5`，`-il` 为 `Int 0`；非负指数三模式一致。
  - **处置（2026-12-12 批次 12）**：新增 `IntegerPowerContract`，IL 对「负的编译期整型常量指数」改走 `LangValueType.Power`，由运行时按解释器契约返回 Int/Double；其余指数保持原生快速路径。三模式 `0.5 / true / true / 0.5`，回归 `CrossModeValueSemanticsTests.NegativeIntegerExponent_ReturnsDoubleAcrossAllThreeModes`，见 batch12.md §4。

- [x] **VM 集合注解元素类型不匹配（`items:list<int> <- {1, "x"}`）在运行期抛未包装 CLR 异常而非 `Old8Exception`**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P1 试点 `P1-DIFF-ERRTIMING-001`。
  - **现象**：解释器在运行期抛 `Old8Exception (TYPE_ERROR)`，IL 在编译期抛 `CompilerException`，而 VM 在运行期抛出非 `Old8Exception` 的普通异常（`变量 'items' 类型不匹配: 期望 list<int>`），且与 `Docs/MODE_SUPPORT.md` 描述的“VM 编译期报错”不一致。
  - **处置（2026-12-12 实测）**：VM 现于注解赋值点运行期抛结构化 `TYPE_ERROR`（`虚拟机执行错误: [TYPE_ERROR] 变量 'x' 类型不匹配…`）；`MODE_SUPPORT.md` 该行 VM 列同步为「运行期 `TYPE_ERROR`」。见治理方案 test.md §8.27。

- [x] **`Docs/MODE_SUPPORT.md` 对 VM 32 位 `int` 溢出结果类型的表述需细化**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P1 试点 `P1-DIFF-INTOVERFLOW-001`。
  - **现象**：`2147483647 + 2147483646` 在解释器返回 `Double(4294967293.0)`，IL 为 32 位回绕 `Int(-3)`，而 VM 实际以 64 位整数 `Int(4294967293)` 保留（非 `double`）。
  - **处置（2026-12-12）**：探针 `TypeOf(2147483647 + 2147483646)` 三模式实测为 `Double`/`Int`/`Int64`；`MODE_SUPPORT.md` 的 IL 边界说明与已知限制对照表已改为「解释器提升 double、IL 32 位回绕、VM 64 位 Int64 保留」。

## 测试体系重构 P2 语法迁移中发现的既有跨模式缺陷（2026-12-08）

- [x] **VM：`is not` 表达式结果丢失（返回 null），IL：`null is not null` 结果错误**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-OP-002-N1` 拆分探针。
  - **现象**：`5 is not null` / `null is not null` 在解释器分别为 `true` / `false`；IL 对 `null is not null` 返回 `true`；VM 对两个表达式均返回 `null`（既非 true 也非 false）。`42 is int`、`"s" is string` 三模式一致。
  - **处置（2026-12-12）**：VM 对 `is not` 的 null 字面量右操作数发出 `IsNull` + `Not`，不再报右操作数错误；IL `GenerateIsNotOperator` 对 null 字面量生成 `ceq` 后取反。`x is null`/`x is not null`/`x is not int` 三模式一致。回归 `CrossModeValueSemanticsTests.NullIdentityCheck_MatchesAcrossAllThreeModes`。见治理方案 test.md §8.15 与 §8.16。

- [x] **VM：逻辑异或 `xor` 结果错误（`true xor false` 返回 false）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-OP-003-N1` 拆分探针。
  - **现象**：`true xor false` 在解释器与 IL 为 `true`，VM 为 `false`；其余 `&&`/`||` 短路行为三模式一致。
  - **处置（2026-12-12）**：VM `BytecodeVisitor` 对 `xor` 不再按相等比较发射，改为真值不等（`NotEqual` 语义）。`true xor false` / `false xor false` / `true xor true` 三模式一致；回归 `CrossModeValueSemanticsTests.NumericOperatorContracts_MatchAcrossAllThreeModes`。见治理方案 test.md §8.15。

- [x] **IL：读取弃元 `_` 的未声明错误在编译期而非运行期**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-LEX-003-E1`。
  - **现象**：`_ <- 1; PrintLine(_)` 在解释器为运行期 `NAME_ERROR`，IL 在编译期以 `CompilerException` 拒绝（`变量 '_' 未声明`），VM 运行期 `NAME_ERROR`。属于静态编译模式的阶段差异，尚未写入 `MODE_SUPPORT.md`。
  - **处置（2026-12-12）**：`MODE_SUPPORT.md` 已知限制新增第 15 条登记该错误时点差异；`LexicalConformanceTests.SYN-LEX-003-E1` 早已用 `ModeOverrides[Il]`（Compile / CompilerException / differenceDocAnchor）表达 IL 预期，两处形成文档与用例闭环。

- [x] **普通固定位置解构元素不足时的行为与 `MODE_SUPPORT.md` 表述需裁决**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 探针 `[a, b, c] <- [1, 2]`。
  - **现象**：解释器未在解构处报错，而是部分绑定 `a`/`b`，后续读取 `c` 才报 `NAME_ERROR`；`MODE_SUPPORT.md` 中“固定位置不足时整体失败、不部分绑定”的表述目前只与剩余解构 `[x, ..rest] <- []`（`INVALID_OPERATION_ERROR`）一致。
  - **处置（2026-12-12）**：文档已明确该保证**仅适用于含 `..rest` 的剩余解构**；无 `..` 的普通固定位置解构三模式尚未统一（解释器静默部分绑定、VM 部分写入后抛错、IL 原子失败），代码对齐另立「短解构三模式行为不一致」待办跟踪。
EOF

- [x] **VM：顶层元组解构目标在脚本结束后不可见（绑定为局部量而非全局量）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-COL-005-N1`，宿主侧 `GetGlobalVariables()` 观察检出。
  - **现象**：`(a, b) <- (1, 2)` 在顶层执行后，解释器/IL 的全局表中可见 `a`/`b`，VM 的 `GetGlobalVariables()` 不包含它们；脚本内读取、赋值与函数访问三模式行为一致（`PrintLine` 输出相同）。`BytecodeVisitor.Statements.Basic.cs` 在名字既非已声明局部也非已声明全局时走 `DeclareLocalVariable`。
  - **处置（2026-12-12）**：顶层解构的 `EmitPattern` 先判捕获/全局；脚本主函数顶层则 `DeclareGlobalVariable` + `StoreGlobal`，其余才落局部。`bytecode.GlobalVariables` 可观察到 `a`/`b`。回归 `CrossModeValueSemanticsTests.TopLevelTupleDestructuring_DeclaresGlobalSlotsInVm`。见治理方案 test.md §8.17。

- [x] **VM：多元素元组的宿主侧表示是右嵌套 CLR 元组**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-COL-001-N1`，宿主观察 `tup = (7, "ok", true)` 检出。
  - **现象**：解释器/IL 观察为 `Tuple(Int(7), String("ok"), Bool(True))`，VM 观察为 `Tuple(Int(7), Tuple(String("ok"), Bool(True)))`；语言层 `tup.Count()`、`tup[0..2]` 与打印 `(7, "ok", true)` 三模式一致。
  - **处置（2026-12-12）**：运行时仍保留右嵌套 `Tuple`（不改变执行语义），把扁平元素登记到 Runtime 侧 `TupleElementStore`；调试器 `DebugValueAccess`、VM 解构与 Conformance 观察转换器统一优先读取登记元素。回归 `CrossModeDefectsRetainedTests.VmMultiElementTuple_HostObservationIsFlat`（3 个元素、索引与长度均按语言层展开）。见 test.md §8.27。

- [x] **非布尔条件 `if 1 { ... }` 三模式行为不一致且都不报错**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-CTL-003` 探针。
  - **现象**：`if 1 { PrintLine("bad") }` 在解释器静默跳过分支（无输出、退出码 0），IL/VM 视为真并执行分支；三模式均未给出 `non_bool_condition_negative` 期望的错误。`END`：与测试目录维度 `non_bool_condition_negative` 冲突。
  - **待办**：裁决非布尔条件应报错还是按真值转换，并统一三端；`SYN-CTL-003-N1` 仅使用布尔条件。
  - **处置**：裁决为语言级类型错误。解释器 `if`/`elif` 要求 `BoolLangValue`；IL 经 `ConditionIlHelper.EmitStrictConditionOperand` 装箱后交 `IlValueBridge.RequireConditionBoolean`；VM 既有 `JumpIfFalseStrict`。三模式均报 `TYPE_ERROR`。回归 `CrossModeDefectsRetainedTests.NonBooleanIfCondition_RejectedAcrossAllThreeModes`。

- [x] **顶层 `break` 三模式不一致：解释器静默接受，IL 报错，VM 抛非结构化异常**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-CTL-007` 探针。
  - **现象**：单独 `break` 在解释器退出码 0、无输出；IL 运行期 `INVALID_OPERATION_ERROR`；VM 抛普通 `Exception`（非 `Old8Exception`）。与目录维度 `outside_loop_or_func_negative` 期望不符。
  - **待办**：三端统一为结构化错误（解释器补检查，VM 包装为 `Old8Exception`），补回归；`SYN-CTL-007-N1` 不覆盖该负例。
  - **处置**：校验前移到解析期：`StatementParser` 在 `ParserContext.LoopDepth == 0` 时对 `break`/`continue` 抛 `SYNTAX_ERROR`，循环体与函数体分别 `EnterLoop`/`EnterFunctionBody`（lambda 体重置循环深度）。回归 `ControlFlowStatementTests.ParseProgram_{Break,Continue}OutsideLoop_ThrowsSyntaxError` 与 `ParseProgram_BreakInsideLoopInFunction_IsAccepted`。

- [x] **for-in 循环变量赋值文档与实际不一致**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-CTL-005` 探针。
  - **现象**：`for x in [1, 2] { x <- x + 1 }` 三模式均静默执行、退出码 0；`Docs/Old8Lang_Grammar.md` §5.4.4 标注该写法为 ❌ 错误。
  - **处置（2026-12-12 裁决）**：三模式行为一致且语义合理（循环变量是每轮局部绑定，重新赋值只影响本轮，不修改源集合、不影响后续轮次），据此修订 Grammar §5.4.4 为允许并注明语义；不新增负例。

- [x] **IL：字典多变量 for-in 中经条件分支写外层变量落到影子局部**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-CTL-005` 探针。
  - **现象**：`total <- 0; for k, v in {"a":1,"b":2} { if k == "a" { total <- total + v } }` 之后 `total` 仍为 0（分支内打印可见 1）；同样写法在解释器/VM 为 1。循环体内直接 `total <- total + v`（无 if）三模式一致。
  - **处置（2026-12-12）**：根因是分支合流时的槽位迁移在每轮循环体重算，把累加值重置回初值。`ControlFlowTypeAnalyzer.PrecomputeLoopBodySlots` 在循环入口前按 `preserveOldValue` 预计算一次，while/for/for-in（含字典路径）统一调用。回归 `CrossModeDefectsRetainedTests.LoopAccumulator_WithObjectTypedAdd_KeepsValueAcrossIterationsInIl`（字典与列表均 `3`）。见 test.md §8.27。

- [x] **VM：`const` 重赋值抛出无错误码的 `VmException`，与解释器/IL 的结构化 `TYPE_ERROR` 不一致**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-CTL-001` 探针（`ro : const <- 1; ro <- 2`）。
  - **现象**：解释器与 IL 抛 `TypeError (Code=TYPE_ERROR)`，VM 抛 `VmException`（`Code=<none>`），宿主分类为 HostException；消息内容三端一致。
  - **处置（2026-12-12）**：VM 新增 `ThrowError` 指令（结构化类别 → `TypeError`/`ArgumentError`/`InvalidOperationError`），只读重赋值发射 `Pop` + `ThrowError("type", ...)`；三模式现均为带 `TYPE_ERROR` 码的语言异常。回归 `CrossModeDefectsRetainedTests.ConstReassignment_ThrowsStructuredTypeError_AcrossAllThreeModes`。

- [x] **`new()` 约束下 `T()` 构造三模式均失败，与 Grammar 示例不符**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-FN-005` 探针（`func makeDefault<T>() -> T where T: new() { return T() }`）。
  - **现象**：`T()` 在解释器/IL 报 `NAME_ERROR`（名称 'T' 未定义），VM 报 `METHOD_NOT_FOUND_ERROR`；`Docs/Old8Lang_Grammar.md` §5.7 泛型约束示例使用了该写法。
  - **处置（2026-12-12 裁决）**：`T()` 类型参数构造不支持，约束只校验调用方类型实参；§5.7 全部 `return T()` 示例改写为传入/返回实例，并加注三模式各自的报错形态。不新增实现。见 test.md §8.27。

- [x] **泛型约束不满足时抛 `ArgumentException`（非结构化语言错误），且 IL 为编译期**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-FN-005` 探针（`func keepRef<T>(item:T) -> T where T: class` 传入 `5`）。
  - **现象**：解释器/VM 运行期抛 `ArgumentException`，IL 在编译期抛 `ArgumentException`；三端消息一致但类型不是 `Old8Exception`，宿主观察归类为 HostException。
  - **处置（2026-12-12）**：解释器 `FuncLangValue`/`TypeTemplate`、IL `GenericMethodSpecializer`/`GenericClassSpecializer`、VM `BytecodeVisitor.ValidateGenericConstraints` 全部改为抛 `TypeError`（`TYPE_ERROR`）；解释器可在语言层 `catch`，IL/VM 为编译阶段同码错误（阶段差异已在 `MODE_SUPPORT.md` 登记模式）。回归 `CrossModeDefectsRetainedTests.GenericConstraintViolation_ThrowsStructuredTypeError`；`TypeTemplateTests` 5 处断言改为 `TypeError`。见 test.md §8.27。

- [x] **VM：带 `where T: class` 约束的泛型函数无法按类实例实参推断类型参数**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-FN-005` 探针（`keepRef(Widget())`）。
  - **现象**：解释器/IL 返回实例，VM 报 `INVALID_OPERATION_ERROR`（无法推断泛型函数 'keepRef' 的类型参数）；显式 `keepRef<Widget>(...)` 未测。
  - **处置（2026-12-12）**：解析器把 `Widget()` 产出为 `CallExpression` 而非 `Instance`，`BytecodeVisitor.TryGetStaticTypeName` 补 `CallExpression` 分支：标识符是类名时静态类型即类名。回归 `CrossModeDefectsRetainedTests.VmGenericInference_AcceptsClassConstructorArgument`。见 test.md §8.27。

- [x] **VM：多余实参被静默忽略，解释器/IL 报 `ARGUMENT_ERROR`**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-FN-001` 探针（`func f(a:int)` 调用 `f(1, 2)`）。
  - **现象**：解释器运行期 `ARGUMENT_ERROR`，IL 编译期 `ARGUMENT_ERROR`，VM 正常返回 `1`（多余实参未校验）。
  - **待办**：VM 增加实参数量上限校验；统一三端错误阶段（IL 编译期差异需在文档登记）。
  - **处置**：VM 经 `NormalizeArguments` 增加上限校验，现三模式均报 `ARGUMENT_ERROR`；IL 编译期阶段差异登记在 `Docs/MODE_SUPPORT.md`「已知限制」。同时修正 IL 多余实参的误导消息（此前对 2 个实参报「必需参数未全部提供」）。回归 `CrossModeDefectsRetainedTests.ExtraPositionalArgument_RejectedAcrossAllThreeModes`。

- [x] **重复形参名在函数声明中被静默接受**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-FN-001` 探针（`func bad(a:int, a:int)`）。
  - **现象**：三模式均正常执行并返回第二个 `a`，无解析/编译错误；与目录负例维度 `missing_extra_duplicate_arg_negative` 的意图不符。
  - **待办**：裁决重复形参是否应拒绝，并在解析或编译期统一校验。
  - **处置**：裁决为拒绝。`ParameterListValidator`（解析期，同步/异步函数共用）对重复形参名抛 `SYNTAX_ERROR`，三模式一致。回归 `FunctionParameterValidationTests.DuplicateParameterName_*`。

- [x] **`params` 参数位置校验缺失/时点不一：VM 完全不校验，解释器与 IL 在执行/编译期报 `SYNTAX_ERROR`**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-FN-001` 探针（`func bad(params xs:array<int>, y:int)` + `bad(1)`）。
  - **现象**：CLI 因预检三模式均报 `SYNTAX_ERROR`；经框架进程内适配器执行时，解释器在 Execute 抛 `SyntaxError`，IL 在 Compile 抛 `SyntaxError`，VM 未校验该规则而是继续执行并在调用处报 `ARGUMENT_ERROR`。`LangParser.Build` 本身不拦截该规则。
  - **待办**：把 `params` 位置规则前移到解析期（三端一致），或至少给 VM 补校验；当前 `SYN-FN-001-E1` 改用解析期可拦的形参列表错误。
  - **处置**：规则前移到解析期 `ParameterListValidator`（唯一、末位、`array<T>`、无默认值），三模式 `LangParser.Build` 即抛 `SYNTAX_ERROR`。回归 `FunctionParameterValidationTests.ParamsParameter_*`。

- [x] **VM：多级类继承（祖父类）直接方法分派触发栈溢出**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-OOP-002` 探针（`Animal` → `Dog` → `Puppy`）。
  - **现象**：`p <- Puppy("Bud"); p.describe(); p.kind()`（`Puppy` 仅覆盖 `kind`，`describe`/`init` 来自祖父类）在解释器/IL 输出 `Dog:Bud,puppy`，VM 报 `Stack overflow. Repeated 306 times`；两级继承（`Dog extends Animal`）直接调用与混合列表多态循环三模式均正常。
  - **待办**：排查 VM 多级继承方法查找/`super` 分派递归；`SYN-OOP-002-N1` 暂用两级继承覆盖 override/super/多态。
  - **处置**：`CallSuperMethod` 改为按调用帧所属类定位声明类后再向父类查找（此前以最派生类为起点自递归）。三模式输出一致；回归 `E2ExecutionIntegrityRegressionsTests.T049_*`，见 `changes/2026-12-12-Todo分阶段治理方案/test.md` §8.6。

- [x] **VM：接口默认方法在未覆盖类上不可见（`METHOD_NOT_FOUND_ERROR`）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-OOP-003` 探针（`interface IResettable { func describe() -> string { return "default" } }` + 未覆盖的 `class Plain implements IResettable`）。
  - **现象**：解释器/IL 输出 `Widget:w,default`，VM 报 `类 'Plain' 中未找到方法 'describe'`；`Docs/MODE_SUPPORT.md` 矩阵标注三模式支持接口默认方法。
  - **待办**：让 VM 在类未覆盖时回退接口默认实现（与 IL 的 `MergeMixinMembers` 对齐）；`SYN-OOP-003-N1` 改用类显式实现的多接口形状。
  - **处置（2026-12-12 批次 11）**：接口编译时缓存模板，把带方法体的默认方法（含父接口）在编译期并入实现类方法表；类自身方法与 mixin 同名优先；类写在接口之前时接口编译后回填。三模式 `default`，回归 `VMInterfaceDefaultAndMixinInheritanceTests`，见 test.md §8.33。

- [x] **VM：父 mixin（`mixin B extends A`）的字段与方法未合并到类实例**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-OOP-004` 探针（`class Item with Counted`，`Counted extends Tagged`）。
  - **现象**：单级 mixin（`class Item with Tagged`）三模式输出 `tag:one,base,item`；带父 mixin 时解释器/IL 输出 `tag:one,count:one,tag:item,item`，VM 先报父字段 `FIELD_NOT_DECLARED_ERROR`，去掉 mixin 字段后报父方法 `METHOD_NOT_FOUND_ERROR`（仅直接 mixin 被合并）。
  - **待办**：VM 递归合并父 mixin（`Docs/MODE_SUPPORT.md` 矩阵声称已支持「含父 mixin」）；`SYN-OOP-004-N1` 暂用单级 mixin 的字段与方法隔离。
  - **处置（2026-12-12 批次 11）**：mixin 的 `ParentClassName` 记入父 mixin 元数据，父字段递归合并；mixin 方法体按「自身+父」字段上下文编译；`CheckTypeMatch` object 重载走 Layout 可赋值集合，父 mixin 方法可收到类实例。三模式 `tag:base|count:0|base/0`，回归同上。

- [x] **接口方法未实现时三模式行为不一：解释器静默通过，IL `RUNTIME_ERROR`，VM `METHOD_NOT_FOUND_ERROR`**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-OOP-003` 负例探针（`class Square implements IShape` 未实现 `area`，调用 `s.area()`）。
  - **现象**：解释器无输出、退出码 0；IL 报 `RUNTIME_ERROR`（CLR invalid program）；VM 报 `METHOD_NOT_FOUND_ERROR`；无统一结构化错误。
  - **待办**：裁决缺失实现应在解析/编译/运行哪个阶段报什么码，并统一三端；当前不纳入负例。
  - **处置（2026-12-13 批次 17）**：仅声明无方法体的接口方法标记 `IsDeclarationOnly`，不加进类型成员表；调用缺失实现三模式统一 `METHOD_NOT_FOUND_ERROR`（解释器/VM 运行期，IL 编译期），实例化仍允许。探针 `iface_missing`/`iface_default` 见 test.md §8.40。

- [x] **泛型类静态成员在 IL 与 VM 不可用**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-OOP-005` 探针（`class Holder<T> { public static count:int <- 0; ... Holder.count <- Holder.count + 1 }`）。
  - **现象**：解释器输出 `null,x,7,3`；IL 编译报「所有函数必须显式声明返回类型」（`init` 已标注 `-> void`，信息误导）；VM 报 `NAME_ERROR 名称 'Holder' 未定义`。`Docs/MODE_SUPPORT.md` §7 声称泛型类支持静态成员。
  - **待办**：补齐 IL/VM 泛型类静态成员访问；`SYN-OOP-005-N1` 暂覆盖显式/推断实例化与可空泛型字段。
  - **处置（2026-12-13 批次 18）**：IL 为非泛型静态壳类型并登记 `LocalManager.ClassVar`，`DotOperatorILHelper` 解析 `Holder.count`/`Holder.bump()`；VM 在 `BytecodeVisitor` 补泛型类静态成员解析。无静态成员的泛型类不生成外壳（避免抢占类名解析）。探针 `/tmp/b18/generic_static.old8` 三模式 `count=2`，特化间共享。见 batch18.md、test.md §8.41。注意泛型类静态成员在特化间是**共享**的（`Counter<int>` 与 `Counter<string>` 同一计数，三模式 1/2/2/0/3/3）。

- [x] **解释器不支持在泛型类体内用 `Counter<T>.count` 形式访问静态成员**
  - **来源**：批次 18 复跑 `GenericClassRetainedTests.GenericClassWithStaticMembers_CompilesAndExecutesCorrectly` 时发现（与本次静态壳改动相关，按硬规则 6 记录）。
  - **现象**：静态方法体内写 `Counter<T>.count <- Counter<T>.count + 1`，`-il`/`-vm` 正常且特化间共享；`-f` 抛 `INVALID_OPERATION_ERROR`「未知的类型: T」。改写为 `Counter.count` 后三模式一致。
  - **待办**：解释器解析 `名称<T>.静态成员` 形式（按类原名回退到共享静态字段）。
  - **处置（2026-12-13 批次 27）**：已在提交 `80560cbe` 修复——解释器 `VisitGenericInstanceExpression` 在类型实参是本类类型参数且非调用时回退原始 `TypeTemplate`，`GenericInstanceExpression` + `LangId` 的静态字段赋值走同名分支，模板与特化共享 `_staticVariableValues`。本次补跨三模式回归 `GenericStaticMemberCrossModeTests.TypeParameterStaticAccess_UntypedField_PrintsSameOutputAcrossModes`（未标注类型静态字段，输出 `1\n2\n`），该类共 4 例。

- [x] **泛型类显式类型参数与构造实参不匹配时 IL 报无错误码的验证失败**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-OOP-005` 负例探针（`Box<int>("nope")`）。
  - **现象**：解释器/VM 运行期 `TYPE_ERROR`（`参数 'v' 类型不匹配`）；IL 编译期报「IL代码验证失败，共发现 1 个错误」且无结构化错误码。
  - **待办**：IL 在泛型特化调用处生成带错误码的 `TYPE_ERROR`（或编译期明确的类型不匹配错误）；补三模式负例回归。
  - **处置（2026-12-13 批次 17）**：`ValidateGenericArguments` 在泛型函数与泛型类 init 生成前校验，IL 编译期报 `TYPE_ERROR`「参数 'v' 类型不匹配」；泛型函数实参不匹配同样收口（`generic_mismatch`/`generic_mismatch2`）。见 test.md §8.40。

- [x] **match 无分支命中时三模式错误形态不一：解释器 `INVALID_OPERATION_ERROR`，IL NRE，VM 无错误码**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-PAT-001` 负例探针（`match 99 { case 1 -> "one" case 2 -> "two" }`）。
  - **现象**：解释器 `INVALID_OPERATION_ERROR`（消息含 `99`），IL `RUNTIME_ERROR` + `Object reference not set to an instance of an object.`，VM 抛「Match 表达式没有匹配的分支」但无错误码（宿主归为 HostException）。Grammar §4.9.5 声称抛 `InvalidOperationError`。
  - **待办**：IL/VM 统一为带 `INVALID_OPERATION_ERROR` 码的结构化错误；补负例回归后启用 `no_match_error` 维度。
  - **处置（2026-12-12）**：三模式统一为 `INVALID_OPERATION_ERROR`，消息均为「Match 表达式没有匹配的分支」。IL 改发 `IlTypeErrors.ThrowInvalidOperation`（此前用 `Ldnull` 构错误对象导致 NRE），VM 改发 `ThrowError("invalid_operation", ...)`，解释器去掉值后缀。回归 `CrossModeDefectsRetainedTests.StructuredErrorContracts_AreConsistentAcrossModes`，见 test.md §8.28。

- [x] **VM：范围模式对非数值输入按数值强制转换，行为错误**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-PAT-001` 探针。
  - **现象**：`case [1~3]` 遇到 `true` 时 VM 匹配成功（`true` 被当成 1），解释器/IL 落到后续分支；遇到字符串 `"hi"` 时 VM 报 `The input string 'hi' was not in a correct format.`；遇到 `3.5`/`null` 后再经 `case n:int if ...` 会触发既有「类型模式守卫求值栈为空」缺陷。
  - **待办**：VM 范围模式仅对可比较数值生效，其他类型按不匹配处理；当前 `SYN-PAT-001-N1` 把字符串分支放在范围分支之前且不匹配非数值输入。
  - **处置（2026-12-12 批次 10）**：`CheckRange` 改用 `TryGetRangeNumeric`，仅 int/long/double/float/char（含对应语言值）参与比较，其余类型直接判不匹配，不再抛宿主 `FormatException`。探针 `true`/`"hi"`/`2`/`3.5`/`null` 三模式均为 `out out in out out`。回归 `VMCollectionAndPatternRegressionTests.RangePattern_NonNumericInputs_AreNotMatched`，见 test.md §8.32。

- [x] **解释器同步生成器在创建时即执行到首个 `yield`，且体内对全局的写入在消费后不可见**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-PAT-006` 探针（生成器体内 `runs <- runs + 1`）。
  - **现象**：`g <- tracked()` 后立即读取全局 `runs`：解释器为 0、消费后仍为 0；IL/VM 创建后为 0、消费后为 1。解释器生成器体在创建时已执行首个 `yield` 前的代码，但写回落在生成器帧内。MODE_SUPPORT 未描述该差异。
  - **待办**：解释器生成器改为首次消费才启动，并把体内全局写入落到共享全局槽位；`SYN-PAT-006-N1` 暂不观察生成器内的全局副作用。
  - **处置（2026-12-13 批次 14 复检未复现）**：探针 `runs <- 0; func tracked() { runs <- runs + 1; yield 1; yield 2 }; g <- tracked(); PrintLine(created); for item in g {...}; PrintLine(after)`
    在主仓 HEAD 三模式均为 `created=0 / item=1 / item=2 / after=1`，创建不再提前执行、全局写入消费后可见，缺陷已由前序批次修复。

- [x] **IL：LINQ 查询结果（静态为 `ListLangValue`）不支持 `.Length` 属性**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-PAT-005` 探针。
  - **现象**：`res <- from x in nums ... select ...; res.Length` 在解释器/VM 可用，IL 编译期报 `INVALID_OPERATION_ERROR 类型 ListLangValue 没有属性 Length`；改用 `res.Count()` 三模式一致。数组 `.Length` 在 IL 正常。
  - **待办**：IL 为列表值补 `Length` 属性（与 `Count()` 等价），或在文档登记仅 `Count()` 可用；`SYN-PAT-005-N1` 统一使用 `.Count()`。
  - **处置（2026-12-12 批次 10）**：`DotOperatorILHelper` 对静态类型为 `ListLangValue` 的 `.Length` 直接发 `GetLength()` 调用，不再落到 CLR 成员查找。group/join/into 三例 IL 与解释器同值；group join 的 `g.Length`（静态 `LangValueType`）仍是独立缺陷，保留待办。回归 `IlTodoBatch10RegressionTests`，见 test.md §8.32。

- [x] **嵌套重抛后捕获到的异常值形态不一：解释器包装成带错误码的文本，IL/VM 保持原始字符串**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-ERR-001` 探针（内层 `catch (e) { throw "outer:" + e }`，外层 `catch (e) { return e }`）。
  - **现象**：IL/VM 返回 `outer:inner`；解释器返回包括 `[RUNTIME_ERROR] ... outer:inner` 与调用栈行的多行文本，并写入 stdout。
  - **待办**：统一嵌套重抛时 `e` 的语言层表示（建议保持被 `throw` 的原值）；`SYN-ERR-001-N1` 暂不打印嵌套重抛的异常内容。
  - **处置（2026-12-13 批次 17 复测）**：探针 `/tmp/b17/ex3_rethrow.old8` 三模式均输出 `rethrow:outer:inner`，解释器不再追加错误码前缀与调用栈；批次 16 的异常路径收口已顺带消除差异。

- [x] **顶层 `defer` 三模式行为不一：解释器/IL 静默忽略，VM 在程序结束前执行**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-ERR-003` 负例探针（顶层 `defer { PrintLine("top") }`）。
  - **现象**：解释器与 IL 只输出 `after`；VM 输出 `after` 后追加 `top`；三模式都不报错。目录维度 `outside_function_negative` 期望报错。
  - **待办**：裁决顶层 `defer` 是否应报错并统一三端；当前不纳入负例。
  - **处置（2026-12-13 批次 16）**：裁决为解析期拒绝；`ParserContext.FunctionScopeDepth` 记录函数/方法/lambda 深度，深度 0 的 `defer` 抛 `SYNTAX_ERROR`，三模式一致。见 batch16.md §2。

- [x] **IL：select 接收分支 `case v from ch` 未绑定接收值（始终得到 0）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-ERR-006` 探针（向 `ChannelCreateBounded(1)` 发送 100 后 `select { case v from ch -> ... }`）。
  - **现象**：解释器/VM 的 `v` 为 100，IL 为 0；发送分支与 `case _ from ch` 丢弃接收在 IL 正常。
  - **待办**：IL select 接收分支把实际值写入目标变量；当前用例只观察发送分支、默认分支与丢弃接收。
  - **处置（2026-12-12 批次 9）**：`VisitSelectStatement` 接收分支改用 `EmitDestructuredStore(name, typeof(object))`，与普通赋值共用目标槽（新建、既有标量、闭包捕获、全局槽）的存储路径，不再新建 `LangValueType` 局部槽。`v <- 0` 后接收 200 三模式均为 `200`；回归 `SelectReceiveBindingIlTests` 3/3，见 test.md §8.31。
  - **遗留**：VM 在函数体内 select 接收后写回外层/全局变量不生效，见下方 VM 条目。

- [x] **VM：函数体内 select 接收写回外层/全局变量不生效**
  - **来源**：批次 9 复核 IL select 接收绑定时顺带探测（`v <- 0` 顶层、函数体内 `select { case v from ch -> ... }`）。
  - **现象**：`-f` 函数内读 `200`、函数返回后外层仍为 `200`；VM 函数内读 `200`，但返回后外层仍为 `0`（写回只落在局部槽）。顶层 select 直接写全局在 VM 正常（`in=200/out=200`）。
  - **处置（2026-12-12 批次 12）**：`BytecodeVisitor` 抽出共享的 `EmitBindingWriteBack`（局部 → 闭包捕获 → 全局 → 主函数顶层 → 新局部），select 接收分支与解构共用，保留只读与注解守卫。三模式 `outer=200`，回归 `VMSelectWriteBackAndTaskResultTests`，见 `batch11-vm-select-task.md`。

- [x] **IL：函数体内 select 引用顶层通道变量报编译期「变量未声明」**
  - **来源**：同上探测。
  - **现象**：顶层 `ch <- ChannelCreateBounded(1)` 后在函数体内 `select { case v from ch -> ... }`，`-il` 编译报 `变量 'ch' 未声明`；通道作为函数参数传入时三模式正常，顶层直接执行 select 也正常。
  - **待办**：IL 的 select 编译路径按普通表达式规则解析外层/全局变量。
  - **处置（2026-12-12 批次 10）**：`GlobalVariableAnalysis` 的自由标识符收集展开 `SelectCase` 的通道/发送值表达式与 case 块，顶层通道因此被提升；接收值按同名槽位类型还原（避免非法 IL）。三模式 `200`，发送分支与 int/string 槽位接收同验。回归 `IlTodoBatch10RegressionTests`，见 test.md §8.32。

- [x] **IL：文件模块别名导入失效（`import { f as g } from "./mod.old8"`）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-MOD-001` 探针。
  - **现象**：`import { helpDouble as hd } from "./modhelper.old8"` 后调用 `hd(7)`，解释器/VM 输出 `14`，IL 运行期 `NAME_ERROR 名称 'hd' 未定义`（普通命名导入与静态类别名导入 IL 正常）。
  - **待办**：IL 导入绑定阶段记录文件模块别名；`SYN-MOD-001-N1` 暂不使用文件模块别名。
  - **处置（2026-12-12 批次 10）**：文件模块内联后将函数（含 `name$类型` 精确键）、类、泛型、模块变量与静态类别名登记到别名键；变量别名按导入时刻副本绑定。三模式 `14`，重复导入不同别名与函数体内使用均验证。回归 `IlTodoBatch10RegressionTests`，见 test.md §8.32。

- [x] **VM：文件模块选择性导入顶层变量失败（`import { value } from "./mod.old8"`）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-MOD-001` 探针。
  - **现象**：模块文件含 `helpValue <- 21`，`import { helpValue } from "./modhelper.old8"` 在解释器/IL 输出 `21`，VM 报 `IMPORT_ERROR 模块中未找到符号 'helpValue'`（模块内函数可被导入）。
  - **待办**：VM 模块导出表纳入顶层变量；`SYN-MOD-001-N1` 暂只导入函数。
  - **处置（2026-12-12 批次 9）**：`ModuleLoader` 编译模块后把全部顶层变量注册为导出符号，`ModuleRegistry` 新增按名解析（含 null 值导出）；`SYN-MOD-001-N1` 增加 `import { varOnly } from "./varsonly.old8"` 变量导入覆盖。回归 `VMImportTests.SelectiveImport_OfTopLevelVariable_ReturnsValue`，见 test.md §8.31。

- [x] **VM：文件模块变量别名导入失败（`import { value as alias } from "./mod.old8"`）**
  - **来源**：批次 10 IL 子代理探针（`/tmp/batch10il/d1e`）。
  - **现象**：模块含 `helpValue <- 21`，`import { helpValue as hv } from "./modhelper.old8"` 在解释器/IL 输出 `21`，VM 报 `IMPORT_ERROR 模块中未找到符号 'helpValue'`；同一文件的函数/类别名在 VM 正常。普通（无别名）变量导入可用。
  - **处置（2026-12-12 批次 12）**：VM 选择性导入补齐模块顶层变量的别名键，按导入时刻的模块全局表副本绑定；与函数别名混用、重复导入不同别名均验证。三模式 `21`，回归 `VMBatch12RegressionTests`，见 batch12.md §3。

- [x] **解释器：字典 `as` 类转换会覆盖同名全局/外层变量**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-MOD-006` 探针。
  - **现象**：`class Pair { public a:int; public b:int }`、全局 `b <- 123`，执行 `p <- {"a": 7, "b": 8} as Pair` 后解释器全局 `b` 变成 `8`（IL/VM 保持 `123`）；字段名与外部变量同名即触发。
  - **待办**：解释器字典→类转换只在实例字段作用域内赋值，禁止写穿外层/全局绑定；`SYN-MOD-006-N1` 改用不与外部变量同名的字段。
  - **处置（2026-12-12 批次 9）**：`AnyLangValue.SetField` 只在内部访问（`isInternalAccess`）时写入外层管理器的同名绑定，非内部字段赋值仅更新实例作用域。`SYN-MOD-006-N1` 增加同名全局 `y <- 999` 覆盖，三模式均为 `7,8,999`。探针 `fields=7,8|outerB=123`（修前解释器 `outerB=8`），见 test.md §8.31。

- [x] **VM：类型注解守卫错误缺少结构化错误码**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-MOD-005` 负例探针。
  - **现象**：`items:list<int> <- {1, "x", 3}` 与 `x:int <- "hello"` 在 VM 抛 `VmException`，`ErrorCode` 为空；解释器/IL 分别为 `TYPE_ERROR`。测试框架已把 `VmException` 归类为语言错误，但契约仍无法断言稳定错误码。
  - **待办**：VM 注解校验抛出带 `TYPE_ERROR` 码的 `Old8Exception`；补三模式负例回归。
  - **处置（2026-12-12）**：复核 `x:int <- "bad"` 三模式均抛 `TYPE_ERROR`（VM 已带结构化错误码，消息为「变量 'x' 类型不匹配…」），本条按实测核销，无需改码；探针见 test.md §8.28。

- [x] **原生 extern 符号解析时点不一：解释器导入时即解析，IL/VM 首次调用才解析**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-MOD-003` 探针。
  - **现象**：仅声明 `extern "libc.dylib" func definitely_not_a_symbol_98765() -> int`（不调用）时，解释器导入阶段报 `INVALID_OPERATION_ERROR`，IL/VM 正常输出后续语句；调用后三模式均报错但错误码不同（解释器 `INVALID_OPERATION_ERROR`、IL `RUNTIME_ERROR`、VM `METHOD_NOT_FOUND_ERROR`）。
  - **待办**：统一解析时点或明确文档化；`Docs/MODE_SUPPORT.md` §12 只写了「缺符号报 `METHOD_NOT_FOUND_ERROR`」，与解释器/IL 实际不符。
  - **处置（2026-12-13 批次 41）**：裁决为「三模式均在首次调用时解析原生符号」——只声明不调用不因缺符号/缺库失败；缺符号统一可捕获 `METHOD_NOT_FOUND_ERROR`，缺库/库格式错误统一可捕获 `IO_ERROR`。解释器 `NativeDllProvider` 导入期只登记签名，委托用 `Lazy<Delegate>` 在首次调用解析；IL 的 P/Invoke 方法外加同签名托管包装，`try/catch` 把绑定失败翻译为语言错误；VM 的缺库/格式诊断走同一映射。探针 `/tmp/b41-extern/`：不调用三模式输出 `after extern`，调用缺符号三模式 `caught:METHOD_NOT_FOUND_ERROR`，缺库/格式错误三模式 `caught:IO_ERROR`，`abs(-42)` 三模式 `42`。回归 `ExternBindingContractTests` 6 例 + 既有 `Extern` 76 例；Conformance `ModuleTypeContract_PassesThreeModes` 31 例通过。MODE_SUPPORT §12 与 ADVANCED_TOPICS 已同步。

- [x] **文档冲突：集合注解元素不匹配在 VM 实际为运行期报错**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-MOD-005` 负例探针。
  - **现象**：`MODE_SUPPORT.md#已知限制` 写「解释器运行期 `TYPE_ERROR`，IL/VM 编译期报错」，实测 VM 在 Execute 阶段抛 `VmException`（`BytecodeCompiler.Compile` 不报错）。
  - **处置（2026-12-12）**：裁决为「VM 运行期结构化报错」：探针现输出 `[TYPE_ERROR] 变量 'x' 类型不匹配: 期望 list<int>`，`MODE_SUPPORT.md` 对照表已改为 VM「运行期 `TYPE_ERROR`」并注明实测日期。见 test.md §8.27。

- [x] **IL/解释器：缺失托管程序集错误消息重复 `.dll` 后缀**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-MOD-002` 负例探针。
  - **现象**：`extern "NoSuchAssembly.dll" GhostLib Nope ghost` 被解释器/IL 报成「无法找到 DLL 文件: NoSuchAssembly.dll.dll」，而 VM 报 `NoSuchAssembly.dll`；不影响错误码与用例断言。
  - **处置（2026-12-12）**：`DllPathResolver.ResolveDllPath` / `BuildErrorMessage` 统一先剥掉已带的 `.dll` 后缀再拼扩展名与消息；三模式现均报 `NoSuchAssembly.dll`，候选路径不再出现 `.dll.dll`。回归 `IlInvalidProgramDefectRegressionTests.MissingNativeAssemblyMessage_DoesNotDuplicateDllSuffix_AllModes`。

- [x] **`VmLifecycleRetentionTests.ThreadAndChannelLifecycle_ReleasesAllTrackedConcurrencyResources` 偶发失败（2026-12-12 已核销）**
  - **处置**：该用例已在 `Sequential`（`DisableParallelization = true`）集合内，全局快照断言为「逐项不超过基线」；完整 Backends 并行默认档 1649 项通过、0 失败，未再出现计数漂移。证据见治理方案 test.md §7.8/§7.9。
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 全量默认档回归（2026-12-08）。
  - **现象**：全量运行时断言 `Expected: 2, Actual: 0`（`VmLifecycleRetentionTests.cs:155`），单独重跑通过；疑似与并发执行下的计时/回收窗口有关，与本次测试框架改动无关。
  - **待办**：判断是否应归入 `Performance` 档或改为确定性的回收等待断言，避免全量档偶发红。

- [x] **IL：`GetMemberInfo(obj, methodName)` 对类实例报“对象不是类实例”**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-GLB-094` 探针。
  - **现象**：`Docs/MODE_SUPPORT.md#12` 标注反射 API IL ✅，但 `GetMemberInfo(Foo(), "bar")` 在 IL 运行期抛 `RUNTIME_ERROR: 对象不是类实例`；解释器/VM 正常。
  - **待办**：补齐 IL 的成员反射或修正模式支持矩阵。
  - **处置（2026-12-12 批次 10）**：`ReflectionHelper.GetMemberInfo` 对非语言值对象（IL 编译生成的 CLR 类实例）补 CLR 成员表回退，返回与解释器同结构的 name/type/isStatic/isPublic/isPrivate/parameterCount/overloadCount；缺失成员三模式同报 `ATTRIBUTE_ERROR`。回归 `IlTodoBatch10RegressionTests`，见 test.md §8.32；`DEF-CONF-API-GLB-011-N1-IL` 已失效（对应一致性条目应可恢复，见 §8.32 备注）。

- [x] **IL：`ReadLine()` / `Input()` 不读取标准输入，返回空串**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-GLB-012` 探针。
  - **现象**：同一用例在解释器/VM 读到 `line1/line2`，IL 返回 `""` 且不输出 `Input` 提示；用例已用 IL 覆写记录该差异。
  - **处置（2026-12-12 批次 12）**：`IOFunctions` 的 IL 路径改为发射 `Console.ReadLine()`（null 收敛空串）与「写提示 + 读一行」，提示实参按推断类型装箱。`printf 'l1\nl2\n' | -f|-il|-vm` 均输出 `prompt:stdin:a=l1|b=l2`，见 batch12.md §5。

- [x] **IL：`Error(...)` 生成无效 IL，整个程序编译验证失败**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-GLB-013` 探针。
  - **现象**：`Error("err-line")` 在 IL 触发 `IL 验证错误 [IL001]: 无效的 IL 代码`；解释器/VM 正常写 stderr。
  - **处置（2026-12-12）**：`ErrorFunction.GenerateIlInternal` 里用 `Ldarg_0` 试图「交换栈顶两个元素」不存在且会多压参数；改为先把消息存局部槽，再按 `get_Error → ldloc → WriteLine(string)` 顺序发射（保持求值顺序不变）。`Error("err-line")` 三模式一致输出到 stderr。回归 `IlInvalidProgramDefectRegressionTests.ErrorFunction_WritesToStderr_AllModes`；`API-GLB-013-N1` 的 `KnownDefectLink` 与目录条目 `DEF-CONF-API-GLB-013-N1-IL` 已删除。
  - **遗留**：多参 `Error(...)` 的 IL 拼接缺陷另立条目，见下条。

- [x] **IL：多参 `Error(...)` 只输出第一个参数**
  - **来源**：修 `API-GLB-013` 时的附带探针（2026-12-12）。
  - **现象**：`Error("a","b",3)` 在解释器输出 `ab3`，IL 只输出 `a`（`ErrorFunction.GenerateIlInternal` 仅取 `parameters[0]`）；`Error("x")` 单参已三模式一致。
  - **待办**：IL 按解释器语义把全部实参转字符串后拼接再写 stderr。
  - **处置（2026-12-12 批次 9）**：IL 先按书写顺序把全部实参求值进 `object[]`，再调用 `ErrorFunction.FormatErrorMessage` 拼接（与 VM 的 `VMValueFormatter.ToDisplayString` 同一套格式化），最后按 `get_Error → ldloc → WriteLine(string)` 写 stderr；`Error("a","b",3)` 三模式均为 `ab3`。回归 `IlVoidReturnRegressionTests.MultiArgumentError_ConcatenatesAllArguments`，见 test.md §8.31。

- [x] **VM：`ForEachAsync` 回调看不到外层局部变量**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-GLB-009` 探针。
  - **现象**：回调内 `res.Add(x)` 首次执行报 `NAME_ERROR: 名称 'res' 未定义`；解释器/IL 正常；当前用例改用无副作用回调覆盖入口。
  - **待办**：修复 VM 异步回调的闭包捕获。
  - **处置（2026-12-12 批次 9）**：`ClosureCaptureAnalyzer` 补齐「表达式型子节点」的捕获分析（函数调用表达式、throw 表达式、yield 表达式、类字段赋值值），`ForEachAsync` 的 async lambda 现可读写外层集合。探针三模式 `count=2`；回归 `VMClosureScopeRegressionTests.AsyncLambdaCapture_AccumulatesAcrossIterations`，见 test.md §8.31。

- [x] **VM：`Aggregate`（含初值重载）与 `First/Last(谓词)` 抛宿主 `ArgumentException`**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-INS-072..075` 探针。
  - **现象**：`{1,2,3}.Aggregate((a,x)->a+x)`、`Aggregate(fn, 10)`、`First(pred)`、`Last(pred)` 在 VM 均抛宿主 `ArgumentException`（「参数必须是累加器函数」/「参数必须是谓词函数」），闭包与具名函数都失败；解释器/IL 正常。宿主异常不能作为语言错误期望，用例已单列为已知缺陷。
  - **待办**：修复 VM 的委托识别，或统一抛 `VmException` 并同步用例。
  - **处置（2026-12-12 批次 10）**：新增 `VmCollectionBridge`（取元素、经 `IVirtualMachine.CallFunctionObject` 调用语言函数对象、真值判定），`ListAggregateMethod`/`ListAggregateWithSeedMethod`/`ListFirstWithPredicateMethod`/`ListLastWithPredicateMethod` 的 VM 路径改走该桥，不再把闭包强转 .NET 委托。探针 `6 / 16 / 2 / 3 / 6` 三模式一致。回归 `VMCollectionAndPatternRegressionTests.AggregateAndPredicateMethods_AcceptLanguageFunctions`，见 test.md §8.32。

- [x] **VM：`Reduce(fn, initial)` 忽略初值**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-INS-041` 探针。
  - **现象**：`{1,2,3}.Reduce((a,x)->a+x, 10)` 解释器/IL 得 16，VM 得 6；`Reduce(fn)` 三端均为 6。用例已用 VM 覆写记录差异。
  - **补充（2026-12-12 批次 2）**：空集合带初值 `{}.Reduce((a:int,x:int)->a+x, 0)` 在 VM 抛宿主
    `InvalidOperationException: 序列不包含任何元素`（解释器/IL 得 0）；Conformance 暂不收录该空集合断言。
  - **待办**：让 VM 的带初值重载真正以初值起算（含空集合直接返回初值）。
  - **处置（2026-12-12 批次 9）**：`LangListReduceMethod.ExecuteInVMInternal` 识别带初值重载并以初值起算，空集合直接返回初值；List/Array/Tuple 共用。三模式 `reduce2=16`、空集合 `0`，`API-INS-A001B/L005B/T002-N1` 的 `KnownDefectLink` 与 3 条 known-defects 基线已删除。回归 `VMReduceInitialValueTests`（3 例），见 test.md §8.31。

- [x] **解释器/IL：`List/Array/Dictionary.ToTuple()` 返回空元组**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-INS-092`、`API-INS-186`、`API-INS-134` 探针。
  - **现象**：`{1,2}.ToTuple()` / `[1,2].ToTuple()` 解释器/IL 的 `Count()` 为 0、`ToStr()` 为 `()`，VM 为 2 个元素；Dictionary.ToTuple 还叠加 VM 宿主异常。用例已用 VM 覆写或已知缺陷记录差异。
  - **待办**：修正 `LangListToTupleMethod` 在解释器/IL 下的元素复制。
  - **处置（2026-12-12 批次 8）**：`LangListToTupleMethod` 改为先取已求值元素、构造带 `ItemValues` 的 `TupleLangValue`；`DictionaryLangValue.GetItems()` 生成的键值对元组同样补齐 `ItemValues`。三模式 `{1,2}.ToTuple()=(1, 2)`、`{"a":1}.ToTuple()=(("a", 1))`，含空形态 `()`。VM 侧另外修正了元素本身是元组时被当作嵌套脊的问题。`API-INS-092/134/186` 目录项转 Mapped，声明 Fact 删除，见 test.md §8.30。

- [x] **VM：`Tuple` 的选择器聚合与 `IndexOf` 失效**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-INS-233`、`API-INS-254..257` 探针。
  - **现象**：`(1,2,3).Sum((x)->x*2)`、`Average(selector)` 在 VM 抛宿主 `InvalidOperationException`（「选择器返回的值必须是数字类型，但得到了 IntLangValue」）；`Min/Max(selector)` 抛 `INVALID_OPERATION_ERROR`（无法对 Int 执行取反）；`(1,2,1).IndexOf(1)` 在 VM 对存在的元素也返回 -1（解释器/IL 为 0）。相同写法在 Array 上三端正常。用例已单列为已知缺陷。
  - **待办**：修正 VM 中 Tuple 实例方法的参数解包。
  - **处置（2026-12-12 批次 10）**：选择器结果统一经 `IlValueBridge.ToDouble` 取数（Sum/Average），Min/Max 比较前 `UnwrapDynamic`，`IndexOf` 把原生实参先 `Wrap` 成语言值再 `Equal`。探针三模式均为 `12 / 4 / 2 / 6`、`0`。回归 `VMCollectionAndPatternRegressionTests.TupleSelectorAggregates_UnwrapLanguageFunctionResults` 与 `TupleIndexOf_WrapsNativeSearchArgument`，见 test.md §8.32。

- [x] **VM：`Tuple.ToDict()` 拒绝元组对/列表对**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-INS-260` 探针。
  - **现象**：`(("a",1),("b",2)).ToDict()` 在 VM 抛宿主 `InvalidOperationException`（「ToDict 要求列表元素是键值对（元组或包含两个元素的列表）」），解释器/IL 正常；改为数组对 `(["a",1],...)` 仍然失败。用例已单列为已知缺陷。
  - **待办**：修正 `LangListToDictMethod.ExecuteInVMInternal` 对 Tuple 实例的元素解包。
  - **复议（2026-12-12 批次 8）**：列表形态 `{{"a",1},{"b",2}}.ToDict()` 与 `(["a",1],["b",2])` 的元素对路径在 VM 已可用；仍失败的是「元组字面量直接包含元组对」`(("a",1),("b",2)).ToDict()`。根因是 VM 右嵌套元组表示无法区分「最后一个元素是元组」与「嵌套脊」，需连同元组表示一起治理，暂留待办。
  - **处置（2026-12-12 批次 13）**：元组构造点登记直接元素（`VmTupleShape` → `TupleElementStore`），`ToDict` 按登记形状取对子，不再把末元素对子当嵌套脊展开。三模式 `{"a": 1, "b": 2}`；值本身是元组的 `(("k",(1,2)),).ToDict()` 也保留嵌套值。回归 `VmBatch13TupleAndStringTests`，见 batch13.md §5。

- [x] **VM：空元组的 `First()`/`Last()`/`Reduce()`/`ElementAt()` 泄漏宿主异常**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-INS-225/227/238/249` 探针。
  - **现象**：对 `(1,2).Slice(1,1)` 得到的空元组，`First()`/`Last()` 在解释器/IL 报 `INVALID_OPERATION_ERROR`，VM 泄漏原始 `InvalidOperationException`；`Reduce(fn)` 解释器报带「执行实例方法」前缀的 `INVALID_OPERATION_ERROR`、IL 为 `RUNTIME_ERROR`、VM 泄漏 `InvalidOperationException`；`ElementAt(0)` 解释器/IL 报 `INDEX_ERROR`，VM 泄漏 `IndexOutOfRangeException`。用例 `API-INS-T008/T009/T013/T014-N1` 以解释器契约（Reduce 含 IL 文档锚点）为准并挂 `KnownDefectLink`。
  - **待办**：VM 空序列分支统一转成语言级错误（`VmException`），或在实例方法层先行判空。
  - **处置（2026-12-12）**：`BaseInstanceMethod.ExecuteInVM` 统一包装：`IndexOutOfRangeException` → `INDEX_ERROR`，`InvalidOperationException`/`KeyNotFoundException` → `INVALID_OPERATION_ERROR`，其余宿主异常兜底为 `INVALID_OPERATION_ERROR`；`Old8Exception` 原样抛出。空元组 First/Last/Reduce 三模式均为 `INVALID_OPERATION_ERROR`，ElementAt 三模式均为 `INDEX_ERROR`（VM 消息不带 `[0, -1]` 区间后缀）。已移除 `API-INS-T008/T009/T013/T014-N1` 的 `KnownDefectLink`、IL 覆写与 4 条 known-defects 基线；回归 `CrossModeDefectsRetainedTests.StructuredErrorContracts_AreConsistentAcrossModes`，见 test.md §8.28。

- [x] **IL：空元组 `Tuple()` 产出的值为 NullLangValue，实例方法报 RUNTIME_ERROR**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-INS-226` 探针。
  - **现象**：`Tuple().FirstOrDefault(7)` 在 IL 抛 `RUNTIME_ERROR: 实例必须实现 ILangList 接口，实际是 NullLangValue`；解释器/VM 返回 7。用例改用单元素元组覆盖重载，空元组缺省回退路径暂未计入三模式契约。
  - **待办**：修正 IL 下空元组的构造。
  - **处置（2026-12-12 批次 8）**：`TupleFunction.GenerateIlInternal` 不再发射 `Ldnull`，改为与元组字面量一致调用 `ValueTuple.Create()`，返回类型同步为 `ValueTuple`。IL 下 `Tuple().Count()=0`、`ToStr()=()`，三模式一致；`tuple()` 别名同一实现。

- [x] **VM：`Dictionary.ToArray()/ToTuple()` 抛宿主 `ArgumentException`**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-INS-133/134` 探针。
  - **现象**：`{"a":1}.ToArray()`/`ToTuple()` 在 VM 抛 `ArgumentException`（「实例必须实现 ILangList 接口…当前类型：Dictionary」）；解释器/IL 下 ToArray 正常，ToTuple 返回空元组。用例已单列为已知缺陷。
  - **待办**：为 Dictionary 提供专用的数组/元组转换。
  - **处置（2026-12-12 批次 8）**：`BaseLangListMethod.GetItemsForVM` 增加 `IDictionary` 分支，按序返回键值对 `Tuple<object?,object?>`；`LangListToArrayMethod.ToArrayNativeHelper` 保留元组元素形态（IL 不再打印成 `["a", 1]`）。三模式 `d.ToArray()=[("a", 1), ("b", 2)]`、`d.ToTuple()=(("a", 1), ("b", 2))`。`API-INS-133/134` 转 Mapped，见 test.md §8.30。

- [x] **VM：`Task.Then/Catch/ContinueWith` 的 `.Result` 传播不稳定**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-INS-195/196/198` 探针。
  - **现象**：VM 下回调本身会执行，但返回任务的 `.Result` 常见为 `null`，重跑偶尔又能拿到回调返回值；解释器/IL 稳定返回回调值。用例改为只断言回调副作用，返回值缺陷单列为已知缺陷。
  - **处置（2026-12-12 批次 12）**：`TaskLangValue.Result` 在任务未完成时阻塞等待（失败/取消同样抛出），与解释器语义一致；修复落在 Runtime 共享值上。三模式 `then=42 / continuewith=6 / catch=caught: boom`，连续 5 次稳定，见 `batch11-vm-select-task.md`。

- [x] **IL：`TaskCompletionSource()` 构造生成无效 IL，整个程序编译验证失败**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-INS-199..204` 探针。
  - **现象**：任何使用 `TaskCompletionSource()` 的程序在 IL 报 `IL001 无效的IL代码（CLR在创建委托时检测到无效IL代码）`；解释器/VM 正常。用例已将 IL 记录为该 API 组在 Compile 阶段的明确不支持。
  - **处置（2026-12-12）**：根因不是构造函数，而是**无返回值调用被当作成员访问接收者**（`tcs.SetResult(41).ToStr()`、`tcs.SetResult(42)` 单独成句后被 `.ToStr()` 串接、乃至 `PrintLine("y").ToStr()`）：IL 的 void 调用不产生栈值，接收者直接取用导致栈下溢。`DotOperatorILHelper.GenerateDotOperator` 在 `leftType == typeof(void)` 时先求值原表达式保留副作用，再把接收者换成 `VoidLangValue.Instance` 按语言值分派；`CompilerVisitor.VisitVoidLangValue` 改为发射该单例，`TypeInferenceVisitor` 同步返回 `typeof(VoidLangValue)`。整个 TCS 组（Set/TrySet/TrySetException/TrySetCanceled）三模式输出一致。回归 `IlInvalidProgramDefectRegressionTests.TaskCompletionSourceApiGroup_MatchesInterpreterOutput_AllModes`、`VoidCallReceiver_MemberAccess_MatchesInterpreter_AllModes`；`API-INS-TSK003-N1` 的 `KnownDefectLink` 与 `DEF-CONF-API-INS-TSK003-N1-IL` 已删除。

- [x] **VM：`Dictionary.Keys()` 返回宿主 `KeyCollection`，无法调用实例方法**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-INS-068` 探针。
  - **现象**：`gb.Keys().Join(",")` 在 VM 报 `METHOD_NOT_FOUND_ERROR: 类 'KeyCollection' 中未找到方法 'Join'`；解释器/IL 正常。
  - **待办**：VM 的 `Keys()` 应返回语言列表或包装为可调用集合。
  - **处置（2026-12-12 批次 8）**：根因是 `InvokeTypeMethod` 与内联缓存都先查 CLR 零参属性，`Dictionary<,>.Keys` 抢在注册表之前返回宿主集合。两处均改为实例方法注册表优先、CLR 属性兜底；`Keys()`/`Values()` 现在返回语言列表，`d.Keys().Count()`、`.Join(",")` 与解释器/IL 一致。`Count`/`Length` 等属性与同名方法结果不变（b8props 探针）。

## 测试体系重构 P3 API 迁移中发现的既有缺陷（2026-12-08）

- [x] **IL/VM：统一模块静态成员访问不可用（Vector2/3/4/N.Zero、VectorN.Unit）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-MOD-165/181/197/212/213` 探针。
  - **现象**：解释器返回向量值；IL 抛出未包装 `NotSupportedException`（归类 `HostException`），VM 抛 `AttributeError`（归类 `LanguageError`）。属平台限制而非语言语义，用例已单列已知缺陷。
  - **处置（2026-12-13 批次 25）**：`NativeAnyLangValue` 静态成员/工厂与构造按语言语义分派，IL 侧 `StandardLibraryILHelper` 识别模块链、别名链与选择性导入的原生类；VM 的模块符号访问与原生接收者调用走同一 Runtime 路径（含内联缓存排除原生接收者）。三种模式输出一致；`API-MOD-VECTOR-STATIC-N1` 移除 KnownDefectLink，`known-defects.json` 删除 IL/VM 两条。回归 `VectorNativeStaticCrossModeTests` 6 例、`ApiVectorModuleConformanceTests` 12 例。见 test.md §8.60。

- [x] **VectorN：`params double[]` 构造无法由语言调用，`Normalize` 不可达**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-MOD-207` 探针。
  - **现象**：`Vector.VectorN(3.0, 4.0, 0.0)` 报参数绑定失败（仅 `VectorN(3)` 单参可用）；零向量调用 `Normalize` 会除零，因此该成员没有可执行路径。
  - **处置（2026-12-13 批次 25）**：构造实参统一经 Runtime 原生工厂绑定并传入位置信息，`params double[]` 现可由多实参调用；零向量 `Normalize` 抛可在语言层捕获的错误。三模式 `(3, 4, 0) → (0.6, 0.8, 0)`，零向量 `norm-caught`。回归 `VectorNativeStaticCrossModeTests.VectorN_ParamsConstructorAndNormalize_AllModes` 与 `ApiVectorModuleConformanceTests` 的 API-MOD-207 探针。

- [x] **IL：值对象 `GetHashCode()` 与相等性不一致**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 Vector 用例。
  - **现象**：`Vector2(3,4).GetHashCode()` 在 IL 与解释器/VM 结果不同且不稳定，无法用于跨模式断言；用例改为只断言哈希字符串非空。
  - **处置（2026-12-12 批次 12）**：`VectorLib` 不再用带进程级随机种子的 `HashCode.Combine`，改为按分量做确定性混合。三模式固定为 `209190912 / 209190912 / 1444413440`，回归断言常量（避免同进程复用种子掩盖问题），见 batch12.md §6。

- [x] **Math.VectorAdd：嵌套列表参数抛宿主 `InvalidCastException`（全模式）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-MOD-104` 探针。
  - **现象**：`Math.VectorAdd([[1.0],[2.0]], [[3.0],[4.0]])` 无法转为 `double[][]`，异常未包装为语言错误，用例无法捕获，单列未执行。
  - **待办**：在绑定层把语言列表转换为 `double[][]` 或抛 `TypeError`。
  - **处置（2026-12-12 批次 26）**：`Math.VectorAdd` 改为 `params object[]`，单个语言二维列表按「内层每行一个向量」逐个转 `double[]`，维度不一致、单元格非数值、实参非列表都抛带参数名的 `ArgumentException`；`FuncLangValue` 的原生方法调用路径把 `ArgumentException`/`InvalidCastException` 一并包装为语言 `ArgumentError`，语言 try/catch 可捕获。三模式探针 `[[1.0,2.0],[3.0,4.0]]` → `[4, 6]`，三类非法实参均 `caught`；回归 `MathLibVectorAddTests` 8 例、`MathVectorAddListArgumentTests` 2 例。见 batch26.md §1。

- [x] **Csv：`WriteCsv`/`WriteCsvFromDictionary` 宿主强转失败**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-MOD-138/139` 探针。
  - **现象**：语言列表/字典实参被直接强转宿主类型抛 `InvalidCastException`，语言层不可捕获；写入与回读维度未执行。
  - **待办**：补齐 Csv 写入侧的集合转换。
  - **处置（2026-12-13 批次 25）**：新增 `libs/Old8LangLib/HostCollectionConverter`，二维行与字典行按语言值实际形态显式转换（布尔/数值按语言显示形式），非法形态抛带参数名的 `ArgumentException` 并由绑定层包装为语言错误；`Csv.WriteCsv/WriteCsvFromDictionary` 形参改为 `object`。回归 `HostCollectionArgumentRegressionTests`（三模式写入回读、空集合）与库级 `CsvTests` 边界。原生模块异常能否被语言 `try/catch` 捕获仍属既有条目（Todo 661/666）。

- [x] **TemplateEngine：`RenderHtml/RenderConfig` 的 `variables` 字典宿主强转失败**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 Template 探针。
  - **现象**：字典字面量无法转为 `Dictionary<string, object>`，变量替换维度未执行，仅验证无变量模板。
  - **待办**：与 Csv 同类，补齐字典参数绑定。
  - **处置（2026-12-13 批次 25）**：同一 `HostCollectionConverter` 递归规范化模板变量表（嵌套字典/列表），`RenderHtml/RenderConfig` 形参改为 `object`；三模式变量替换、嵌套与循环渲染一致。回归 `HostCollectionArgumentRegressionTests` 与 `TemplateEngineTests`。

- [x] **ML：分类标签 schema 不匹配与训练产物退化（2026-12-13 批次 41 已修复）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-MOD-260..262/265/266/268..272` 探针。
  - **现象**：`TrainLogisticRegression`/`TrainFastTreeClassification` 期望标签为 Boolean，CSV 加载器却给 Single；回归/KMeans 训练可跑通但返回的 `ITransformer` 退化为 `List<object>`，导致 Evaluate/Save/Load 链不可达。
  - **待办**：统一标签列类型并在返回时保留训练器宿主对象。
  - **处置（2026-12-13 批次 41）**：绑定层 `NormalizeClassificationLabel` 把 Boolean/数值/文本标签统一为 Boolean（非零即真、`"true"`/`"false"` 解析）；训练方法返回不实现集合接口的 `MlModelHandle`，Evaluate/SaveModel 接受句柄并兼容宿主 `ITransformer`。三模式实测「训练→评估→保存→加载」全链路通过，证据见 `changes/2026-12-12-Todo分阶段治理方案/batch41-libs.md`。

- [x] **Database：ORM 的 `Type`/CLR 实体参数无法由语言构造（2026-12-13 批次 41 已裁决：文档化宿主专用）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-MOD-293/298/300/301/304` 探针。
  - **现象**：`Delete/Insert/Update(entity)` 与 `QueryAll/QueryById(entityType)` 需要 CLR 对象或 `System.Type` 实参，语言侧没有对应值，单列未执行。
  - **待办**：设计语言侧实体/类型描述符，或调整 API 签名。
  - **处置（2026-12-13 批次 41）**：语言侧无 CLR 实体/`System.Type` 构造能力，ORM 入口明确为宿主专用；绑定层新增可捕获的 `ARGUMENT_ERROR` 诊断，并把 `ExecuteQuery/ExecuteNonQuery/ExecuteScalar` 的语言字典参数规范化为 Dapper 命名参数。文档见 API_REFERENCE §4.11 与 MODE_SUPPORT「扩展库宿主专用入口」。

- [x] **Serialization：Protobuf 与 `Type` 参数入口对语言不可用（2026-12-13 批次 41 已裁决：文档化宿主专用）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-MOD-274/275/279..283` 探针。
  - **现象**：反序列化需要 `System.Type`，Protobuf 系列要求 protoc 生成的 `IMessage` 类型；语言值触发宿主异常，7 项单列未执行。
  - **待办**：决定是否为语言提供类型令牌，或文档明确这些 API 仅供宿主使用。
  - **处置（2026-12-13 批次 41）**：反序列化目标类型没有语言侧等价物（`GetType("X")` 传给宿主是字符串），4 个反序列化入口明确为宿主专用并给出 `ARGUMENT_ERROR`；序列化入口保持语言可用。7 项清单与逐项未执行原因见 `batch41-libs.md`。

- [x] **Database：`ExecuteQuery` 返回的 `DapperRow` 语言侧字典转换失败**
  - **来源**：`changes/2026-12-12-Todo分阶段治理方案/batch41-libs.md` 探针。
  - **现象**：Dapper 行实现 `IDictionary<string, object>`，而 `ObjToValue` 的字典分支只识别 `Dictionary<,>`/非泛型 `IDictionary`，语言侧打印为「字典转换失败: Unable to cast object of type 'DapperRow'…」。
  - **待办**：在绑定层把行物化为语言字典列表（会改变 C# 宿主现有的 `dynamic` 行契约），或扩展运行时的字典转换识别泛型 `IDictionary<,>`。
  - **处置（2026-12-13 批次 42）**：选择扩展运行时转换（不改绑定层行契约）。`ObjToValue` 的非泛型 `IDictionary` 分支保留，其余实现泛型 `IDictionary<,>`/`IReadOnlyDictionary<,>` 的宿主对象按 `IEnumerable` 枚举条目 `Key`/`Value` 递归转换；`DapperRow` 打印为 `{"Id": 1, "Name": "alice"}`，`rows[0]["Name"]` 三模式可取 `alice`。回归 `HostDictionaryConversionTests`、`DatabaseBindingContractTests`、`DatabaseRowDictionaryTests`，见 `batch42-dapper.md`。

- [x] **全局 `Assert(actual, expected)` 在 IL/VM 不校验、恒返回 true（2026-12-12 已修复）**
  - **处置**：IL 求值两侧参数后调用 `AssertHelper.AssertValues` 比较并抛 `AssertionError`，VM 走同一实现；集合按元素比较、整数按精确值比较。Conformance `API-GLB-017-N1` 移除 KnownDefectLink，三模式现均须报错。证据见 `changes/2026-12-12-Todo分阶段治理方案/test.md` §7。
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-GLB-114` 探针（同时澄清文档冲突）。
  - **现象**：解释器不等时抛 `AssertionError`；IL（`Ldc_I4_1`）与 VM（直接返回 true）未实现断言，负例在两端静默通过。用例已按实测编码逐模式契约。
  - **待办**：在 IL/VM 实现相等比较与 `AssertionError`，或文档标注该限制。

- [x] **IL：`TestRunner.GetStatistics` 静态类分派缺失**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-STC-051` 探针。
  - **现象**：解释器/VM 返回空统计字典；IL 报 `RUNTIME_ERROR: Method 'System.RuntimeType.GetStatistics' not found`（把静态类当作 CLR 类型反射）。
  - **处置（2026-12-12 批次 12）**：`DotOperatorILHelper` 对 `TestRunner` 改走专用路径，实参经 `IlValueBridge.Wrap` 收集后调用新增的 public 桥 `TestRunnerClassLangValue.InvokeFromIl`；类型推断返回 `LangValueType`。Conformance `API-STC-TR001..TR009` 三模式全绿，命名实参行为保持既有契约，见 batch12.md §7。

- [x] **API 清单生成器：Vector 类成员按名称并集产生 8 个伪入口（2026-12-12 已加 phantom 标记）**
  - **处置**：`tests/Catalog/api-catalog.json` 中 8 个伪入口加 `"phantom": true`；`ApiVectorModuleConformanceTests` 读取目录并逐个断言该标记，防止后续误补契约。证据见治理方案 test.md §7。
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 Vector 目录校验。
  - **现象**：`Vector2/3/4/N` 的成员按名称并集生成，导致 `Vector2.ToArray`、`Vector3.Unit`、`Vector4.Cross`、`VectorN.Cross` 等实际不存在的入口进入清单。
  - **待办**：清单生成按具体类（而非名称并集）展开成员，或增加 `phantom` 标记。

- [x] **进程内 VM 的 `./` 相对导入以工作目录为基准，与解释器/IL/CLI 不一致**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P4 文件桥接探针。
  - **现象**：入口位于 `imports/relative_import.old8` 时，解释器/IL 与 CLI 三模式都按入口所在目录解析 `./lib/util.old8`；进程内 VM（`CreateVirtualMachine(bytecode, workspaceDirectory)`）只按工作目录解析，报 `IMPORT_ERROR`。P4 共享文件用例已改为入口位于工作区根目录以覆盖三模式，未掩盖该差异。
  - **待办**：确认 VM 模块加载在设置工作目录后是否应优先使用源文件目录，并与 CLI 行为对齐。
  - **处置（2026-12-12 批次 9）**：`BytecodeFile` 新增非序列化 `SourceFilePath`，`BytecodeCompiler.Compile(ast, sourceFilePath)` 记录入口路径，`ModuleLoader` 优先以源文件所在目录为解析基准（为空时回退 baseDirectory）。回归 `VMImportTests.RelativeImport_ResolvesAgainstSourceFile_WhenBaseDirectoryDiffers`，见 test.md §8.31。

- [x] **VM：`break` 退出 `try` 时跳过同级 `finally`**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P4 高风险交互探针 `P4-HRI-002`。
  - **现象**：解释器/IL 在 `break` 跳出循环时执行 `try` 的 `finally`（累计 `total=23`）；VM 跳过 `finally`（`total=22`）。`return`/`throw` 展开路径三模式一致。
  - **待办**：在 VM 的循环跳转指令中派发未完成的 finally 区域，并与解释器/IL 对齐；对齐后移除 `HighRiskInteractionConformanceTests` 的 VM 覆写并更新 `MODE_SUPPORT.md` 已知限制第 14 条。
  - **处置（2026-12-12 批次 9）**：VM 的 break/continue 跳转在离开 `[TryStart, FinallyEnd)` 区域前展开未完成的 finally（含 finally 内 return/throw/嵌套与去重缓存）；`P4-HRI-002` 三模式均 `break=23`，VM 覆写、守卫 Fact 与 `DEF-CONF-P4-HRI-002-VM` 基线已删除。回归 `VMBreakFinallyUnwindTests`（9 例），见 test.md §8.31。

- [x] **VM 生命周期资源快照测试在并行全量档下偶发失败（全局状态竞态）（2026-12-12 已核销）**
  - **处置**：P6 已把全局快照断言从「完全相等」改为「逐项不超过基线」，并将测试类放入 `Sequential`；本轮完整 Backends 并行默认档 1649 项通过、0 失败，隔离与断言均成立。证据见治理方案 test.md §7.8/§7.9。
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P6 全量验收（默认档 8163 项并行运行）。
  - **现象**：`VmLifecycleRetentionTests.ThreadAndChannelLifecycle_ReleasesAllTrackedConcurrencyResources` 断言 `ResourceManager.GetActiveResourceSnapshot()` 前后相等，实测 `Expected: 2, Actual: 0`；单跑该套件 3/3 通过。其他并行集合在本测试的 before/after 快照之间创建并释放并发资源，导致全局计数漂移。
  - **处置**：P6 已把全局快照断言从「完全相等」改为「逐项不超过基线」，仍能检出本用例新增的滞留资源；完全按「本测试自有资源」比对仍待后续改造。

## R3 场景覆盖扩展中发现的问题（2026-12-08）

- [x] **VM：String 实例方法越界参数泄漏原始 CLR 异常**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 字符串边界探针（`API-INS-S005-N1`）。
  - **现象**：`"abc".Substring(5)` 解释器报 `ARGUMENT_ERROR/ArgumentError`，IL 包装为 `RUNTIME_ERROR/Old8Exception`；VM 直接抛 `ArgumentOutOfRangeException`，未包装为语言错误，进程内分类为 `HostException`。用例以正确契约（`ARGUMENT_ERROR`）锁定并挂 `KnownDefectLink`，VM 记为 `KnownFailure`，不计通过。
  - **处置（2026-12-12 实测）**：VM 现报 `[ARGUMENT_ERROR] 参数错误：起始索引 10 超出范围 [0, 5]`；已移除 `API-INS-S005-N1` 的 `KnownDefectLink` 与 `DEF-CONF-API-INS-S005-N1-VM` 基线。见 test.md §8.27。
  - **收口（2026-12-12 第七批补丁）**：IL 不再按原生调用包装为 `RUNTIME_ERROR`——`StringSubstringMethod` 的 `ParameterTypes` 声明使 IL 注册表解析匹配不到原生 int 实参而退回 CLR 原生调用，去掉后走语言实现，三模式均报 `ARGUMENT_ERROR/ArgumentError`；`ModeOverrides` 已移除，MODE_SUPPORT §已知限制 15 同步更新。

- [x] **IL：native 数组元素赋值生成无效 IL**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 字符串副作用探针。
  - **现象**：`a <- "xy".ToCharArray(); a[0] <- "Q"` 在解释器/VM 正常；IL 编译通过但运行时报 `IL代码验证失败 [IL001] Common Language Runtime detected an invalid program`（委托创建期）。R3 用例已改用不含 native 数组元素赋值的副作用断言。
  - **处置（2026-12-12）**：`"xy".ToCharArray()` 实际是 `ListLangValue`（实现 `ILangList`，既非 `LangObject` 也非宿主 `IList`），索引写入的分派没有命中分支、什么都没发射，集合/索引/值三个值滞留在求值栈上。`CompilerVisitor` 的 `TryCreateIndex` 路径补 `ILangList.Set` 发射（索引与值都包成语言值，与解释器的元素类型转换一致），`IlIndexHelper.SetObjectItem` 的动态路径同步支持；越界与非整数索引仍按语言错误抛出。回归 `IlInvalidProgramDefectRegressionTests.LanguageListElementAssignment_WritesAndConvertsElementType_AllModes`、`LanguageListElementAssignment_BoundsAndIndexType_ThrowLanguageErrors_AllModes`。

- [x] **VM：String 实例方法参数越界泄漏宿主异常（Repeat/PadLeft/PadRight/FromBase64）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 字符串边界探针扩展（`API-INS-S005` 同族）。
  - **现象**：`"abc".Repeat(-1)`、`"abc".PadLeft(-1, "x")`、`"abc".PadRight(-1, "x")`、`"####".FromBase64()` 在解释器/IL 为语言错误，VM 直接泄漏 `ArgumentException`/`FormatException` 宿主异常（进程内归为 `HostException`）。
  - **处置（2026-12-12）**：`BaseInstanceMethod.ExecuteInVM` 把 `ArgumentException` 包装为带方法名的 `INVALID_OPERATION_ERROR`，`FormatException` 包装为 `CAST_ERROR`；`StringFromBase64Method` 自身改抛 `INVALID_OPERATION_ERROR`。上述四项三模式均为 `INVALID_OPERATION_ERROR`（消息前缀因模式而异：解释器含「执行实例方法」、VM 含「X 方法调用失败」，主体文本一致）。回归 `CrossModeDefectsRetainedTests.StructuredErrorContracts_AreConsistentAcrossModes`，见 test.md §8.28。
  - **遗留**：`"abc".Replace("a", "b", 3 个参数)` 的实参数量错误在解释器报 `ATTRIBUTE_ERROR`、IL/VM 报 `INVALID_OPERATION_ERROR`，属另一类重载解析差异，未在本批处理。

- [x] **VM：值类型转换/约束错误泄漏宿主异常，且 `ToInt` 返回值类型名为 `Int64`**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 值类型探针（`API-INS-V004/V005/V006`）。
  - **现象**：`(-1).ToChar()`、`(-4).Sqrt()` 在解释器/IL 为语言错误，VM 抛原始 `FormatException`/`ArgumentOutOfRangeException`（进程内 `HostException`）；`TypeOf((42).ToInt())` 在 VM 为 `Int64`，与 MODE_SUPPORT「类型名统一为 Int」不符。
  - **待办**：VM 实例方法调用将转换异常包装为语言错误；VM 的 `ToInt` 结果归一为语言 `Int` 类型名。
  - **处置（2026-12-12）**：`(-1).ToChar()` 三模式均为 `CAST_ERROR`（`FormatException` → `CastError`）；`(-4).Sqrt()` 三模式均为 `INVALID_OPERATION_ERROR`（`ArgumentException` 包装，VM 消息带「Sqrt 方法调用失败」前缀）；`TypeOf((42).ToInt())` 三模式均为 `Int`（VM 不再返回 `long`）。已移除 `API-INS-V004/V005/V006-N1` 的 `KnownDefectLink`、IL 覆写与 3 条 known-defects 基线；回归 `CrossModeDefectsRetainedTests.ToInt_ReportsIntTypeAcrossModes` 等，见 test.md §8.28。

- [x] **IL：`Assert.Equal("a", "a")` 栈溢出**
  - **来源**：治理方案第七批补回归时发现（`CrossModeDefectsRetainedTests` 中字符串断言触发）。
  - **现象**：`Assert.Equal("a", "a")` 在 `-il` 抛出 `Stack overflow.`，进程终止；解释器/VM 正常。把断言改为 `Assert.Equal(true, x == "Int")` 可规避。与本次修复无关，按硬规则 6 记录。
  - **待办**：检查 IL 的 `AssertHelper.AreEqual` 对字符串实参的分派，可能是比较器递归调用自身。
  - **处置（2026-12-12 批次 9）**：`AssertHelper.AreEqual` 对 `TypeLangValue` 这类「解包原地返回」的语言值无限自递归；解包结果与输入同引用时不再递归。回归 `IlVoidReturnRegressionTests.StringAssertEqual_DoesNotStackOverflowInIl`，见 test.md §8.31。

- [x] **`TypeValue.IsAssignableFrom` 非类型实参三模式不一致**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 TypeValue 探针（`API-INS-TV004-N1`）。
  - **现象**：`TypeOf(42).IsAssignableFrom(42)`：解释器 `INVALID_OPERATION_ERROR`；IL 编译期生成无效 IL（`[IL001]`）；VM 返回 `false` 不报错。
  - **待办**：统一为语言级类型错误（解释器契约），并复查 IL 对 `TypeLangValue` 实参的调用生成。
  - **处置（2026-12-12 批次 10）**：`RequireTypeArgument` 共享校验（`TypeLangValue`）接入解释器/IL/VM 三个路径，IL 发 `object` 装箱后调用运行期校验，不再是 `[IL001]`。三模式均为 `INVALID_OPERATION_ERROR`，消息「IsAssignableFrom 参数必须是 TypeLangValue」。回归 `TypeValueAssignableFromCrossModeTests`，见 test.md §8.32。

- [x] **List：`ToTuple()` 在解释器/IL 返回空元组**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 List 实例方法探针（`API-INS-092`）。
  - **现象**：`{1, 2}.ToTuple()` 解释器/IL 得到 `Count()=0`、`ToStr()=()`；VM 返回 `(1, 2)`。空列表形态三模式一致。
  - **待办**：把 List→Tuple 的转换在解释器与 IL 后端补成真实拷贝；修好后移除声明 Fact `ListToTuple_IsDeclaredEmptyInInterpreterAndIl` 并恢复可执行用例。
  - **处置（2026-12-12 批次 8）**：与上方 `List/Array/Dictionary.ToTuple()` 条目同一修复；声明 Fact 已删除，`API-INS-L009/L012/L013-N1` 恢复可执行 `ToTuple` 断言，见 test.md §8.30。

- [x] **IL：捕获 void 返回的实例方法结果生成无效 IL**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 List 实例方法探针（`Insert`）。
  - **现象**：`r <- a.Insert(0, 9)` 后使用 `r`（如 `r.ToStr()`）在 IL 编译期报 `[IL001] invalid program`（委托创建期）；解释器得到空值、VM 得到 `null`。
  - **待办**：对返回 void 的实例方法调用不生成结果值或生成统一 `NullLangValue`，避免非法 IL；Conformance 用例目前只断言 Insert 的列表状态。
  - **处置（2026-12-12 批次 9）**：`BaseInstanceMethod.GetReturnType`、`BaseGlobalFunction.GetReturnType` 与 `InstanceMethodTypeResolver.MapIlBridgeReturnType` 把 void 统一为 `VoidLangValue`，`BaseGlobalFunction.GenerateIl`、`IlNativeCollectionBridge`、`DotOperatorILHelper` 在 void 调用后恰好补一个 `VoidLangValue.Instance`，`IlCompletionSourceHelper` 的 void 方法改为返回该哨兵。回归 `IlVoidReturnRegressionTests.VoidInstanceMethodResult_CapturedIntoVariable_DoesNotProduceInvalidIl`，见 test.md §8.31。

- [x] **解释器：全局函数抛出的宿主异常不被 try/catch 捕获**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 全局函数非法实参探针（`API-GLB` 并发/原子族）。
  - **现象**：`MutexTryLock(42, 10)`、`Cancel(42)`、`ChannelCreateBounded(0)`、`SemaphoreCreate(-1, 5)`、`CyclicBarrierCreate(0)`、`CountDownLatchCreate(-1)` 在 try/catch 内仍直接终止解释器（宿主 `ArgumentException`/`ArgumentOutOfRangeException` 逃逸）；`Sleep(1.5)`、`AtomicIntCreate("x")` 抛宿主 `InvalidCastException` 同样逃逸。IL/VM 对同一调用能返回语言错误或正常执行。
  - **待办**：解释器在全局函数调用边界把宿主异常包装为语言级错误（与实例方法 `Old8Exception` 路径一致），使 try/catch 可捕获。
  - **处置（2026-12-12 批次 10）**：`Instance.TryExecuteGlobalFunction` 把非 `Old8Exception` 宿主异常包成 `InvalidOperationError`（消息前缀「调用全局函数 {名} 时发生错误: 」，与 VM 边界一致），`Sleep` 接受 `DoubleLangValue` 并取整。IL 侧并发函数的整数实参经 `ConcurrencyIlHelpers.EmitLoadIntArgument` 装箱后走 `RequireIntArgument` 运行期校验，`AtomicIntCreate("x")` 不再生成 `[IL001]`，三模式 `caught=1`。探针 `caught=6`、`Sleep(1.5)` 三模式一致。回归 `GlobalFunctionHostExceptionWrappingTests`、`AtomicIntArgumentValidationIlTests`，见 test.md §8.32。

- [x] **IL：void 返回全局函数结果被捕获时生成无效 IL**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 全局函数返回语义探针（`API-GLB` 并发族）。
  - **现象**：`r <- MutexLock(m)`、`r <- SemaphoreAcquire(s)` 等把 void 全局函数结果赋给变量，IL 编译期报 `[IL001] invalid program`（委托创建期）；解释器/VM 返回空 `Value`。与上方 Insert 的实例方法缺陷同类，但发生点在 `BaseGlobalFunction.GenerateIl`。
  - **待办**：全局函数 IL 生成同样对 void 结果统一返回 `NullLangValue` 或禁止结果入栈，消除非法 IL。
  - **处置（2026-12-12 批次 9）**：`BaseGlobalFunction.GetReturnType` 把 void 声明统一为 `VoidLangValue`，`GenerateIl` 对 `ReturnsVoid` 补发 `VoidLangValue.Instance`；`IlCompletionSourceHelper` 的 Set/Cancel 族同步返回该哨兵。回归 `IlVoidReturnRegressionTests.VoidGlobalFunctionResult_CapturedIntoVariable_DoesNotProduceInvalidIl`；void 结果三模式均显示为空值，见 test.md §8.31。

- [x] **IL：反射函数以基元接收者调用生成无效 IL**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 反射非法实参探针（`API-GLB-092/094/096/100/101`）。
  - **现象**：`GetField(42, "x")`、`SetField(42, "x", 1)`、`GetClassInfo(42)`、`GetTypeInfo(42)`、`GetMemberInfo(42, "x")` 在 IL 编译期报 `[IL001] invalid program`；解释器/VM 抛 `ATTRIBUTE_ERROR`/`ArgumentError`。以类实例为接收者时三模式正常（`API-GLB-010/011`）。
  - **待办**：复查反射函数的 IL 生成对非类实例接收者的类型分支，统一走语言级错误路径。
  - **处置（2026-12-12 批次 9）**：新增 `ReflectionIlRuntime`，实参按值类型装箱为 `object`，接收者经类实例检查、类型名经字符串检查后再调用，不合格统一抛 `InvalidOperationError`（`INVALID_OPERATION_ERROR`，消息「对象不是类实例」/「类型名必须是字符串」）。三模式错误码与消息一致，不再出现 IL001。回归 `IlInvalidProgramDefectRegressionTests` 新增 7 例；Conformance `API-GLB-010-E1` 覆盖 5 个 API 的 `invalid_args_negative`，见 test.md §8.31。
  - **遗留**：类实例接收者的 `GetMemberInfo` 在 IL 仍报「对象不是类实例」，属 `DEF-CONF-API-GLB-011-N1-IL`，不在本次范围。

- [x] **IL：零参 `Tuple()` 返回 null，`.Count()` 直接抛 ILangList 断言**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 全局函数边界探针（`API-GLB-106`）。
  - **现象**：`Tuple().Count()` 解释器/VM 得 0，IL 报 `RUNTIME_ERROR`（`实例必须实现 ILangList 接口，实际是 NullLangValue`）。带参 `Tuple(...)` 三模式正常。
  - **待办**：零参 `Tuple()` 在 IL 返回真实空元组而非 null；修好后恢复 `API-GLB-106` 的 boundary 用例。
  - **处置（2026-12-12 批次 8）**：与上方「IL：空元组 `Tuple()` 产出的值为 NullLangValue」同一修复（`TupleFunction` 发射 `ValueTuple.Create()`）。`API-GLB-106` 的 `boundary`/`return_value_and_type` 维度已恢复：`API-GLB-001-N1` 增加 `Tuple().ToStr()=()`、`Count()=0` 断言，目录排除项移除，见 test.md §8.30。

- [x] **全局函数非法实参的跨模式行为差异（静默接受/异常类型不一致）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 全局函数非法实参探针。
  - **现象**：`char("A")`、`Len(42)`、`Sleep(1.5)`、`GetEnv(42)`、`Lock("abc")`、`Spawn(42)`、`Assert(false, "x")`、`ToObj(42)` 在 VM 被静默接受或返回非错误结果，解释器/IL 抛错或崩溃；`GetType("NoSuch")` 解释器/IL 抛错、VM 返回 null。这些维度的 Conformance 用例已按「无三模式统一契约」逐项排除并记录原因。
  - **待办**：逐个入口明确「接受任意值」还是「抛语言错误」，对齐三种模式后再恢复覆盖。
  - **进展（2026-12-13 批次 15）**：探针（`/tmp/b15/g_*.old8`）三模式已对齐：`char("A")=A`、`GetEnv(42)=null`、`Sleep(1.5)` 一致返回空值、`Len(42)` 三模式均 `INVALID_OPERATION_ERROR`（IL 为编译期同码）、`ToObj(42)` 三模式 `TYPE_ERROR`、`Lock("abc").ToStr()=abc`（IL/VM 现转发内部值实例方法）、`GetType("NoSuch")` 三模式 `INVALID_OPERATION_ERROR`。仍不一致：`Spawn(42)` 在 `-f` 为 `TYPE_ERROR`、VM 静默返回 `Thread#1`（IL 编译期报错）；`Assert(false, "x")` 未复测。本项保持打开，仅剩 Spawn/Assert 两入口。
  - **处置（2026-12-13 批次 28）**：`Spawn` 在三种模式统一校验目标类型：IL 改用 `IlValueBridge.EmitLoadWrapped`（不再为字面量实参生成无效 IL），VM 新增 `SpawnFunction.ValidateRuntimeTarget`，非法实参抛可捕获的 `TYPE_ERROR`（文案「期望 FuncValue or AsyncFuncValue，但得到 Int」）；`Assert(false, "x")` 复测三种模式本就都抛 `ASSERTION_ERROR`。探针 `/tmp/b28/{spawn,assert,both}.old8` 三模式逐行一致（`spawn:TYPE_ERROR`、`assert:ASSERTION_ERROR`、`caught=2`），合法 `Spawn(f, 21)` 仍可取回 42。回归 `SpawnAndAssertArgumentContractCrossModeTests` 4 例。

- [x] **锁定变量未知成员的错误码因模式而异**
  - **来源**：批次 15 Agent A 复核 `Lock("abc")` 成员转发时发现（低优先级）。
  - **现象**：`Lock("abc").NoSuchMember` 解释器报 `ATTRIBUTE_ERROR`，VM 报内部 `MethodNotFoundError`（经反射分派包装），IL 的 `ExceptionWrapper` 对未知成员仍抛 `MissingMemberException`。
  - **待办**：统一为语言级 `ATTRIBUTE_ERROR`。
  - **处置（2026-12-13 批次 16）**：IL 的 `DotOperatorILHelper` 对 `LockedVariableLangValue` 接收者转发给内部值，未知成员经 `GetLockedVariableProperty` 抛 `AttributeError`；`p11_lockmember` 三模式均 `ATTRIBUTE_ERROR`，已知成员 `.Value`/`.ToStr()` 不变。见 batch16.md §2。

- [x] **静态类方法命名参数的跨模式行为不一致（API-STC）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 静态类族探针（Assert / Task / Thread / TaskScheduler / TestRunner / Mock）。
  - **现象**：解释器在静态类路径丢弃命名实参（Assert 24/24 全报「提供 0 个」；Task/TR/Mock 命名调用报元数错误）；VM 对 Assert/Task/Thread.Sleep/TestRunner.Describe|It|Test|RunTest|RunSuite/Mock.CreateMock|Verify*|CreateStub/GetCallSummary 均可命名调用，但 PrintSummary/PrintDetailed/GetStatistics 命名调用在字节码编译期报「不支持命名参数」，Mock.StubReturns/PrintCalls 因参数名表与实现签名不一致报元数错误；IL 对 Assert 命名/空元数报编译期 `INVALID_OPERATION_ERROR`，对 Task/Thread 静态类命名调用报 `IL代码验证失败` 或编译期 `ARGUMENT_ERROR`。对应维度用例按实际行为登记为 Difference/排除，见 `update-api-catalog.py` 的 STC 块。
  - **待办**：统一静态类方法命名参数解析（解释器补齐、VM 参数名表与实现对齐、IL 生成按期次实参），并统一错误阶段与错误码。
  - **处置（2026-12-13 批次 14）**：参数名表收敛到 Runtime 的 `StaticClassNamedArguments`（唯一真源），解释器 `Dot` 分发先重排再求值、VM 的 `VmStaticClassRegistry` 转发同一张表、IL 在静态类分派前重排；表项与实现签名对齐（`PrintSummary/PrintDetailed/GetStatistics`、`StubReturns(stub, methodReturns)`、`PrintCalls(mock, methodName)` 等）。缺参/未知参数/重复参数统一 `ARGUMENT_ERROR`，解释器为运行期，IL/VM 为编译期（静态类在编译期解析，属既有阶段差异）。探针 `Assert/Task/Thread/TestRunner` 命名调用三模式均 `task=7`、`tr=1/1`；Mock 命名调用解释器/VM 可用，IL 的 Mock 静态类仍未实现（独立缺口），因此 Mock 相关维度的目录排除项暂保留，待 IL Mock 实现后一并恢复。回归 `StaticClassNamedArgumentTests`（7 例）。

- [x] **Mock 验证失败抛宿主 Exception，语言 try/catch 不可捕获**
  - **来源**：R3 静态类族探针（`Mock.VerifyCalled/VerifyNotCalled/VerifyCallCount/VerifyCalledOnce/VerifyLastCallArgs`）。
  - **现象**：解释器与 VM 的验证失败输出 `Mock 验证失败: ...` 且 `错误类型: Exception`，无结构错误码；框架将其判为 HostException，不能作为语言级负例。IL 在 `CreateMock` 阶段即 `RUNTIME_ERROR`（静态类未实现）。
  - **待办**：验证失败改为抛语言级 `Old8Exception`（给出稳定错误码），使 `error_behavior` 维度可按语言错误断言；修好后恢复 API-STC-056..060 的负例。
  - **处置（2026-12-13 批次 14）**：五个 Verify* 捕获 `AssertLib.AssertionException` 后改抛语言级 `AssertionError`（`ASSERTION_ERROR`），解释器/VM 的 `try/catch` 均可捕获（探针 `verify=ASSERTION_ERROR`）。IL 的 Mock 静态类仍未实现，负例只在解释器/VM 恢复。回归 `StaticClassNamedArgumentTests.MockVerificationFailure_IsCatchableAssertionError_InInterpreterAndVm`。

- [x] **MockObject 实例方法在 VM 未分派**
  - **来源**：R3 静态类族探针（`m.Call(...)` 后接 Verify* 的场景）。
  - **现象**：VM 下 `m.Call("foo", ...)` 报 `METHOD_NOT_FOUND_ERROR: 类 'MockObject' 中未找到方法 'Call'`，导致 `VerifyNotCalled/VerifyCalledOnce/VerifyLastCallArgs` 的正向与失败路径无法在 VM 构造调用记录；解释器正常。
  - **待办**：VM 补齐 MockObject 的 Call/RecordCall/GetCallCount 等实例方法分派。
  - **处置（2026-12-13 批次 14）**：VM 反射调用入口识别 `MockObjectLangValue` 后转回语言值交给 `Dot` 分派（与解释器同一条逻辑），`m.Call("foo", 1, 2)`、`m.GetCallCount("foo")` 与命名参数 Verify* 在 VM 均可用，输出与解释器一致（`[1] (1, 2)`、`calls=1`）。回归同上文件 `MockNamedArgumentsAndInstanceCall_DispatchInInterpreterAndVm`。

- [x] **Task 故障任务传播在解释器/VM 抛宿主 Exception**
  - **来源**：R3 静态类族探针（`Task.WaitAll([Task.FromException("e1")])`）。
  - **现象**：解释器/VM 输出 `命令执行错误/虚拟机执行错误: e1` 且 `错误类型: Exception`（无结构错误码），框架判为 HostException；IL 为 `RUNTIME_ERROR`。`Task.FromException(...).Await()` 三模式均为语言错误，正常覆盖。
  - **待办**：WaitAll/WaitAny 的故障任务聚合异常统一包装为语言级 RUNTIME_ERROR。
  - **处置（2026-12-13 批次 14）**：解释器 `TaskClassLangValue` 与 IL 等待路径捕获整段 `AggregateException`，经 `TaskFaultError.FromAggregate` 折叠为 `RUNTIME_ERROR`（消息带各故障任务信息），三模式均可被语言 `try/catch` 捕获（探针 `caught/done`）。`WaitAny` 三模式本就返回不抛（`done`），维持既有语义。IL 里读取 `e.ErrorCode`/`e.Message` 仍是既有 `ExceptionWrapper` 成员缺口，见本文件对应待办。回归同上文件 `TaskWaitAllFault_IsCatchableRuntimeError_InAllThreeModes`。

- [x] **JSON/通道小差异：`JsonDeserialize("{}")`、`ToObj("[]")`、空通道 `TryReceive`**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 全局函数边界探针。
  - **现象**：`JsonDeserialize("{}")` 解释器返回无 `Count` 方法的 `__JsonObject__`（IL/VM 返回 0）；`ToObj("[]")` 在 VM 序列化为 `null`（解释器/IL 为 `[]`）；空通道 `ChannelTryReceive(ch, 0)` 解释器返回空字符串、IL/VM 返回 null。对应维度的用例已规避这些形态并记录排除原因。
  - **待办**：统一 JSON 对象包装与空值返回契约；空通道非阻塞接收统一返回 null。
  - **进展（2026-12-13 批次 16）**：`JsonDeserialize("{}")` 已三模式 `Count=0`（新增运行时值 `JsonObjectLangValue`，`ToObj` 产出该类型）。`ToObj("[]")` 在 VM 仍为 `null`、空通道解释器仍返回空字符串两项未动，本项保持打开。
  - **处置（2026-12-13 批次 23）**：解释器 `StringLangValue.ToObj` 改为按 `JsonDocument` 顶层种类分派：对象得 `JsonObjectLangValue`、数组得填充 `Values` 的 `ListLangValue`、标量得原始值，与 IL/VM 原生结果一致；`ChannelTryReceive` 超时/空通道解释器改回 `null`。探针 `/tmp/b23js/toobj.old8`（`toobj=false,true,0`，`num=42`，`obj=1,1`）、`/tmp/b23js2/main.old8`（`arr=true,false,2`；`objCount=1,a=true,false`）、`/tmp/b23js/main.old8`（`recv=true`）三模式逐字一致；回归 `CrossModeCollectionValueSemanticsTests.JsonDeserializeAndToObj_TopLevelArrayAndScalar_MatchAcrossModes` 与 `ConcurrentPrimitiveTests.Channel_BoundedTrySendAndTryReceive_HandleCapacityAndTimeout`（`null` 断言）。

- [x] **OS.Process 空命令的跨模式行为差异**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 OS 模块边界探针。
  - **现象**：`OS.Process("")` 在解释器抛宿主异常（带 .NET 堆栈，语言 try/catch 不可捕获），VM/IL 抛可捕获的语言错误。对应 `API-MOD-002:boundary` 维度按「无三模式统一契约」排除。
  - **待办**：空命令统一为语言级 `ARGUMENT_ERROR`（或一致的返回值契约），再恢复边界覆盖。
  - **处置（2026-12-13 批次 15）**：新增 `HostExceptionBridge` 在模块桥接边界翻译宿主异常（`ArgumentException` 族 → `ARGUMENT_ERROR`），三模式均可被 `try/catch` 捕获且 `e.ErrorCode="ARGUMENT_ERROR"`（探针见 batch15.md §2）。回归 `NativeModuleHostExceptionTests.OsProcess_EmptyCommand_IsCatchableArgumentError`。

- [x] **Time.GetLocalTime/GetUtcTime 额外实参在解释器抛宿主 FormatException**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 Time 模块非法实参探针。
  - **现象**：`Time.GetLocalTime(1)`、`Time.GetUtcTime(1)` 在解释器把额外实参当格式串，抛宿主 `FormatException`（不可被语言 try/catch 捕获）；VM/IL 抛可捕获的语言元数错误。对应 `API-MOD-045/046:invalid_args_negative` 维度按「无三模式统一契约」排除。
  - **待办**：解释器对零参时间入口的额外实参做元数校验，或统一为可选格式串的语言级错误。
  - **处置（2026-12-13 批次 15）**：`FormatException` 经 `HostExceptionBridge` 统一为 `ARGUMENT_ERROR`，三模式探针一致 `time=ARGUMENT_ERROR`。回归 `NativeModuleHostExceptionTests.TimeGetLocalTime_NonStringFormat_IsCatchableArgumentError`、`TimeGetUtcTime_...`。

- [x] **Csv 空内容/空文件解析抛宿主异常**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 Csv 模块边界探针。
  - **现象**：`Csv.ConvertCsvToJson("")` 与 `Csv.ConvertCsvToJsonFile(空文件)` 在解释器抛宿主异常（CsvException/ArgumentNullException，语言 try/catch 不可捕获），VM/IL 为可捕获的 RUNTIME_ERROR。对应 `API-MOD-134/136:boundary` 维度按「无三模式统一契约」排除。
  - **待办**：空内容解析统一为语言级参数错误或返回空结果的确定性契约。
  - **处置（2026-12-13 批次 15）**：空内容 → `ARGUMENT_ERROR`、空文件 → `RUNTIME_ERROR`，三模式一致且可捕获。回归 `NativeModuleHostExceptionTests.CsvConvertCsvToJson_EmptyContent_...`、`CsvConvertCsvToJsonFile_EmptyFile_...`。

- [x] **TemplateEngine 空模板文本抛宿主异常**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 Regex/Template 模块边界探针。
  - **现象**：`TemplateEngine.RenderHtml("")`/`RenderConfig("")` 在解释器/VM 抛宿主异常（「模板未加载」InvalidOperationException，不可捕获），IL 为 RUNTIME_ERROR。对应 `API-MOD-148/149:boundary` 维度按「无三模式统一契约」排除。
  - **待办**：空模板输入统一为语言级参数错误，或把「模板未加载」改为可捕获的语言错误码。
  - **处置（2026-12-13 批次 15）**：`InvalidOperationException` 经 `HostExceptionBridge` 统一为 `RUNTIME_ERROR`，三模式可捕获。回归 `NativeModuleHostExceptionTests.TemplateEngine_EmptyTemplate_IsCatchableRuntimeError` 族。

- [x] **Vector 静态成员经模块别名/选择性导入访问的跨模式差异**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 Vector 模块探针。
  - **现象**：`V.Vector2.Zero`（别名链式访问）解释器正常、IL 正常（需同名选择性导入）、VM 报 `ATTRIBUTE_ERROR: 类型 'Value' 没有属性 'Vector2'`；`VectorN.Zero/Unit` 选择性导入形式 VM 报 `METHOD_NOT_FOUND_ERROR`；`Vector2.Zero` 等选择性导入在 IL 触发 `IL001 无效的 IL 代码` 编译失败。直接模块路径 `Vector.Vector2.Zero` 三模式正常（normal 已覆盖）。对应 5 个静态入口的 alias 维度按「无统一导入形态契约」排除。
  - **待办**：统一静态成员在别名链、选择性导入、直接模块路径三种形态下的解析与分派。
  - **处置（2026-12-13 批次 30 复核）**：已由 `778d0c81`（补齐 Vector 原生类静态成员三模式访问）与后续 `0600896d` 修复，此前仅未回勾。`VectorNativeStaticCrossModeTests.ModuleQualifiedStaticMembers_PropertyAndFactory_AllModes` 与 `ModuleAliasAndSelectiveImport_StaticMembers_AllModes` 覆盖直接路径、别名链 `V.Vector2.Zero`/`V.VectorN.Unit`、选择性导入 `Vector2.Zero`/`VectorN.Zero/Unit` 及别名构造，三模式输出一致；本批定向复跑该类 7/7 通过。

- [x] **Vector 零参方法多余实参的跨模式差异**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 Vector 模块非法实参探针。
  - **现象**：`GetHashCode(1)`、`ToString(1)`、`Normalize(1)`、`ToArray(1)` 在解释器被忽略（正常返回），VM/IL 抛可捕获语言错误。对应 12 个入口的 `invalid_args_negative` 维度按「无三模式统一契约」排除。
  - **待办**：解释器对零参实例方法的多余实参做元数校验。
  - **处置（2026-12-13 批次 27）**：已在 `778d0c81` 修复——`NativeAnyLangValue.Dot` 改经 `TryBindNativeArguments` 按形参元数绑定，无 `params` 且实参超上限时抛 `ArgumentError`。探针 `/tmp/b27_t845.old8` 三模式均 `caught=4`。补回归 `VectorNativeStaticCrossModeTests.ZeroParameterMethods_ExtraArguments_CaughtCounterAndRecovery_AllModes`（含捕获后实例状态可恢复），该类 7 例。`d.Keys(1)`/`i.ToString("X")` 等非 Vector 路径仍忽略多余实参，另记条目。

- [x] **Vector 构造与静态工厂非法实参的跨模式差异**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 Vector 模块非法实参探针。
  - **现象**：`Vector2(1.0)`/`Vector3(1.0)`/`Vector4(1.0)`（半参构造）、`VectorN()`、`VectorN("x")` 在解释器抛宿主异常（不可捕获），VM/IL 抛语言错误；`VectorN.Unit()`/`Unit(3)`/`Unit(3,9)` 在 IL 抛宿主异常，解释器/VM 为语言错误。对应 `API-MOD-212:invalid_args_negative` 等维度已排除；构造本身不单列入口。
  - **待办**：统一构造器与静态工厂的参数校验错误为语言级错误。
  - **处置（2026-12-13 批次 27）**：宿主异常不可捕获已在 `778d0c81` 与 `c81c99c4` 收口；剩余差异是 `VectorN.Unit(3,9)` 在原生实例方法路径被泛化 catch 转成 `INVALID_OPERATION_ERROR`。`NativeAnyLangValue.Dot` 在泛化 catch 前新增 `catch (ArgumentException)` → `ArgumentError`，8 类非法实参三模式统一 `ARGUMENT_ERROR`（探针 `/tmp/b27_t850.old8` `caught=8`）。回归 `VectorInvalidArgumentContractCrossModeTests` 10 例、库级 `VectorInvalidArgumentTests` 7 例。

- [x] **非 Vector 实例方法的多余实参仍被解释器忽略**
  - **来源**：2026-12-13 批次 27 修 Todo 845 时的邻近探针。
  - **现象**：`d.Keys(1)` 走 `DictionaryLangValue.Dot` 特判、`i.ToString("X")` 走 `Instance.FromClassToResult` 旧反射兜底，二者在 `-f` 忽略多余实参；VM/IL 报可捕获错误。
  - **待办**：这两条旧分派路径同样按形参元数校验，补三模式回归。
  - **处置（2026-12-13 批次 31）**：`DictionaryLangValue.Dot` 的 `Keys`/`Values` 特判在多余实参时抛 `ArgumentError`；`Instance.Dot` 的反射兜底按形参元数（静态方法去 `this`）拒绝多余实参，删除原先截断实参的循环。探针 `/tmp/b31/keys_extra.old8`：`-f` 为 `ARGUMENT_ERROR 期望最多 0 个参数`，`-il` 编译期「方法 'Keys' 未找到」、`-vm` `METHOD_NOT_FOUND_ERROR`，三模式均拒绝。回归 `ExtraArgumentRejectionCrossModeTests`（3 例）。`ToString("X")` 的 IL/VM 差异见「批次 31 探针顺带发现」。

- [x] **`CollectionLengthAlias_CallableAcrossModes` 偶发失败：IL 输出未过滤编译提示**
  - **来源**：2026-12-13 批次 27 修 Todo 845 时全量 Backends 偶发。
  - **现象**：该用例按精确 stdout 断言，IL 模式的 `[编译信息] 编译成功` 行偶发未被过滤（单独运行通过），疑与并行 Console 捕获/编译提示时序有关。
  - **待办**：与 batch27 修 `GenericStaticMemberCrossModeTests` 同法：位置无关地剥离编译提示，或把用例并入串行集合。
  - **处置（2026-12-13 批次 28）**：根因是并行集合下多个用例同时 `Console.SetOut` 互踩，输出互相串入；`MathVectorAddListArgumentTests`、`ErrorSurfaceCrossModeBatchTests` 与本类同源，一并并入 `[Collection("Sequential")]`。探针复跑：三类单独运行样本（2/7/1 例）全过；PR 门禁复跑见 test.md §8.63。`AsyncAwaitTryBlockTests.AwaitInsideNestedTryBlocks_CompilesAndExecutesCorrectly` 属异步时序偶发（不采集 Console），复跑通过，继续观察。

- [x] **严格档 Conformance 的已知缺陷用例计数抖动（3 ↔ 5）**
  - **来源**：2026-12-13 批次 28 严格档首跑 5 失败、复跑 3 失败（993 通过）。
  - **现象**：稳定失败的 `API-STC-TASK002-N1`、`TASK004-N1`、`THREAD001-N1` 之外，首跑多出 2 条（落在 `API-STC-TASK003-N1`、`API-INS-TV004-N1` 一带的已知缺陷台账项）。严格档把 `KnownFailure` 与 `KnownDefectRecovered` 都判失败，这两条在异步/时序影响下是否命中 `failureContains` 不稳定，导致计数在 3 与 5 间抖动。
  - **待办**：固定这两条已知缺陷用例的观察窗口或错误文本匹配，或把它们移入串行/单进程隔离级别；必要时拆分 `known-defects.json` 的条目。
  - **调查（2026-12-13 批次 41）**：判定逻辑中没有随机分支。3 条挂 `KnownDefectLink` 的用例（TASK002/TASK004/THREAD001）在严格档被构造性判失败，3 是下限；增量来自 `API-STC-TASK003-N1`、`API-INS-TV004-N1` 的**真实失败**（它们没有 `KnownDefectLink`，对应缺陷已由 `50d494c8` 修复）。定向 3 轮与严格档首轮复跑均只剩 3 条，当前树不复现 5。剩余是 `known-defects.json` 的 `conformanceEntries` 旧指纹（`run=null`、`IL001`、`预期语言错误，但实际执行成功`）会让 `conformance_report.py` 确定性报 `RecoveredNeedsReview`，清理需人工确认，另记条目。

- [x] **MachineLearning 缺参调用在解释器/VM 抛宿主异常**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 MachineLearning 模块非法实参探针。
  - **现象**：`InitMlContext()`、`LoadDataFromCsv()`、`SplitData()`、`SplitData(data)`（缺 testFraction）在解释器与 VM 抛宿主异常（不可被语言 try/catch 捕获，脚本中止），IL 为可捕获的语言错误。对应 `API-MOD-263/264/267:invalid_args_negative` 维度按「无三模式统一契约」排除。
  - **待办**：模块桥接层对缺参调用统一做元数校验并抛语言级 ARGUMENT_ERROR。
  - **处置（2026-12-13 批次 15）**：缺参/强转失败统一走 `HostExceptionBridge`（`InvalidCastException` → `ARGUMENT_ERROR`），限定调用形式 `Module.Method` 三模式一致；探针 `ml=ARGUMENT_ERROR`。裸名 `SplitData()` 仍只在 `-f` 解析（可捕获 `NAME_ERROR`/`METHOD_NOT_FOUND_ERROR`），属导入形态限制非宿主泄漏。回归 `NativeModuleHostExceptionTests.MachineLearning_*` 族。

- [x] **IL：把 void 模块调用的结果赋给变量生成无效 IL**
  - **来源**：批次 15 Agent B 复核时发现（与宿主异常修复无关，按硬规则 6 记录）。
  - **现象**：`x <- MachineLearning.InitMlContext(1)` 在 IL 编译期报 `[IL001]`；解释器/VM 得到空值。与既有「void 实例方法/全局函数结果捕获」同类，但发生在模块静态调用路径。
  - **待办**：模块调用发射对 void 返回同样补哨兵或拒绝结果入栈。
  - **处置（2026-12-13 批次 16）**：`StandardLibraryILHelper` 识别模块/导入函数的 CLR void 返回，弹栈后压入 `VoidLangValue.Instance`，静态结果类型按 object；`p9_voidmod` 三模式 `x=`。见 batch16.md §2。

- [x] **模块内 `FuncLangValue` 调用的错误位置恒为 `0:0`**
  - **来源**：批次 15 Agent B 复核时发现（低优先级）。
  - **现象**：`OS.Process("")` 等模块方法抛语言错误时，三模式错误位置均为 `0:0`，不利于定位。
  - **待办**：模块桥接把调用点位置传入 `FuncLangValue`。
  - **处置（2026-12-13 批次 16）**：`CallExpression` 携带源码位置；IL `StandardLibraryILHelper.InvokeTarget` 增加调用点参数，VM `CallNative` 传 `position`。`p10b_modpos` 三模式均指向第 2 行（VM 列为 12，其余为 1）。见 batch16.md §2。

- [x] **后缀自增/自减作为表达式时值语义与语句形式矛盾**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-OP 运算符探针。
  - **现象**：`i++ * 2`（无括号）三模式均报 SYNTAX_ERROR；`x <- (i++) * 2` 三模式一致返回 `(i+1)*2` 且 `i` 不变（如 i=3 得 8,3；`2 * (i--)` 在 i=5 时得 8,5），自增自减的副作用被丢弃。对应 `SYN-OP-004:precedence_with_mul` 维度按「无稳定意图契约」排除。
  - **待办**：明确后缀表达式语义（应返回旧值并修改变量），统一无括号表达式的语法支持，再恢复该维度。
  - **处置（2026-12-13 批次 16）**：新增 `PostfixUpdateExpression`，返回旧值并写回；解析优先级高于 `*`（`k++ * 2` 即 `(k++) * 2`）。非变量目标（`true++`/`[1,2]++`）仍回落旧形式报 `INVALID_OPERATION_ERROR`。`p4_postfix` 三模式 `6,4 / 10,4 / 6,4`。见 batch16.md §2。

- [x] **IL：布尔/列表执行 `++` 静默产出数值垃圾**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-OP 运算符探针。
  - **现象**：`true++` 在解释器/VM 报 INVALID_OPERATION_ERROR，IL 正常退出并得到 `2`；`[1, 2]++` 在解释器/VM 报错，IL 得到 `828737`。字符串 `++` 三模式一致拼接 `"a1"`。对应 `SYN-OP-004:non_numeric_negative` 维度按「无三模式统一负例契约」排除。
  - **待办**：IL 对非数值类型自增做类型校验并抛语言错误。
  - **处置（2026-12-12 批次 13）**：`++` 落加法路径；IL 加法对非原生数值静态类型改走 `IlDynamicArithmetic.Add` 语言层分派。`true++`、`[1,2]++` 三模式均 `INVALID_OPERATION_ERROR`，字符串拼接与列表相加保持可用。回归 `IlBatch13OperatorSafetyTests`，见 batch13.md §3。

- [x] **IL：字典相加静默产出数值垃圾**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-OP 运算符探针。
  - **现象**：`{"a": 1} + {"b": 2}` 在解释器/VM 报 INVALID_OPERATION_ERROR，IL 正常退出并得到 `1054619200`；列表/集合相加三模式一致。对应集合拼接维度只覆盖列表与集合。
  - **待办**：IL 对字典 `+` 抛语言级操作错误。
  - **处置（2026-12-12 批次 13）**：字典静态类型经语言层 `IlDynamicArithmetic.Add` 分派，三模式均 `INVALID_OPERATION_ERROR`（解释器/IL 消息一致，VM 为虚拟机口径）。回归 `IlBatch13OperatorSafetyTests`，见 batch13.md §3。

- [x] **void 表达式参与空值合并 `??` 的跨模式差异**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-OP 运算符探针。
  - **现象**：`r <- v() ?? 1`（v 返回 void 并打印）在解释器/VM 继续执行且 `r` 为空串（输出 `after=`），IL 编译期抛 CompilerException「空值合并 '??' 的操作数不能是 void 表达式」。对应 `SYN-OP-006:void_not_null` 维度按「无三模式统一契约」排除。
  - **待办**：统一 void 表达式参与 `??` 的行为（建议三模式一致的语言级错误）。
  - **处置（2026-12-13 批次 16）**：以既有 Conformance `AsyncVoidAwaitTests`（T13）为准，统一为 **void 透传**：左侧 void 结果非 null，右侧不求值。IL 把 void 有效类型映射为 object（栈上 `VoidLangValue` 哨兵），解释器保持「非 null 直接返回」。`p5_voidqq` 三模式 `v` / `after=`。见 batch16.md §2「裁决修订」。

- [x] **安全成员访问 `?.` 单跳保护的跨模式差异**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-OP 运算符探针。
  - **现象**：`b?.child.tag`（b 非空、child 为 null）解释器报 ATTRIBUTE_ERROR（NullLangValue 没有属性 tag），IL 抛宿主 `NullReferenceException`（RUNTIME_ERROR），VM 报 NULL_REFERENCE_ERROR；三者错误码与阶段均不相同。对应 `SYN-OP-007:single_hop_protection` 维度按「无三模式统一语言错误契约」排除。
  - **待办**：明确 `?.` 只保护一跳后的缺失成员语义，统一为语言级 NULL 引用错误。
  - **处置（2026-12-12 批次 13）**：IL 在 `?.` 之后的首个普通成员访问前补 `IlTypeErrors.GuardNonNullReceiver`，接收者为 null/NullLangValue 时抛 `NULL_REFERENCE_ERROR`；`GetDynamicObjectProperty` 同步改为语言错误。探针 `holder?.child.tag` 三模式均 `NULL_REFERENCE_ERROR tag`；正常 `empty?.label` 仍返回 null。回归 `IlBatch13OperatorSafetyTests`，见 batch13.md §4。

- [x] **VM：`42 is double` 返回 true**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-OP 运算符探针。
  - **现象**：`42 is double` 在解释器/IL 为 false，VM 为 true；`42 is int`、`"s" is string`、`42 is string` 三模式一致。当前 `SYN-OP-002:is_type_narrowing` 只覆盖三模式一致的 `is` 形态。
  - **处置（2026-12-12）**：VM `IsType` 对 `double` 要求运行期值确实是 Double，整数不再按可加宽匹配；赋值/形参的 int→double 放宽仍保留。`42 is double` 为 false、`42 is int` 为 true，三模式一致。回归 `CrossModeValueSemanticsTests.NumericOperatorContracts_MatchAcrossAllThreeModes`。见治理方案 test.md §8.15。

- [x] **管道运算符把下一行表达式当作目标的跨模式差异**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-OP 运算符探针。
  - **现象**：`r <- 5 |>` 后换行接 `PrintLine("x")` 时，解释器/VM 将下一行作为管道目标执行（输出 `5x`），IL 编译失败（IL001 无效的 IL 代码）；`5 |> 3` 三模式一致在 Parse 阶段报 SYNTAX_ERROR（已覆盖）。
  - **待办**：让行尾悬空 `|>` 三模式一致报语法错误，禁止跨行吞掉下一条语句。
  - **处置（2026-12-13 批次 16）**：`ExpressionParser` 在 `|>` 后检查右侧 token 行号，跨行即抛 `SYNTAX_ERROR`；`p2_pipe` 三模式解析期报错。行首 `|>` 继续上一行的写法仍可用。见 batch16.md §2。

- [x] **字典重复键的跨模式差异**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-COL 集合语法族探针。
  - **现象**：`{"a": 1, "a": 2}` 在解释器正常执行且 Count 为 2（首次值生效、第二次被忽略但占位），IL 抛 RUNTIME_ERROR（重复键），VM 后者覆盖（Count 为 1，取值为 2）。对应 `SYN-COL-001:duplicate_dict_key` 维度按「无三模式统一契约」排除。
  - **待办**：确定重复键语义（报错或固定覆盖方向）并三模式统一。
  - **处置（2026-12-13 批次 16）**：定为「最后写入胜出」：解释器原地覆盖、IL 字典字面量改用索引器 `set_Item`（不再 `Add`）。`p6_dupdict` 三模式 `1:2`，Count=1。见 batch16.md §2。

- [x] **集合解构失败非原子且 IL 无法在 try/catch 中捕获**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-COL 集合语法族探针。
  - **现象**：`(a, b, c) <- (1, 2)` 与 `[n, a, b, ..t] <- [9]` 报错前已部分写入目标（解释器/VM 输出 `1,1,2`），非「原子失败」；IL 中对解构错误执行 try/catch 无法捕获、进程直接退出。对应 `SYN-COL-007:insufficient_elements_atomic_negative` 维度暂不覆盖。
  - **待办**：解构先校验后写入（原子语义），并让 IL 的 try/catch 能捕获解构错误。
  - **处置（2026-12-13 批次 20）**：IL 与 VM 的嵌套元组写回前新增整棵模式预校验（`EmitValidateNestedTupleBranches`，逐层调用 `StageTupleFixed`/`__tuple_destructure_fixed`）；IL 定长数组路径改用 `StageArrayFixed`，错误统一为运行期 `INVALID_OPERATION_ERROR`（可被 try/catch 捕获）。探针 `/tmp/b20destr1.old8` 三模式 `1|1|2|3`；回归 `CrossModeDestructuringAtomicityTests`（10 例，含嵌套、非可索引分支、深嵌套与 try/catch）。

- [x] **IL：带类型标注目标的解构缺少类型校验**
  - **来源**：2026-12-13 批次 20 解构代理发现（按硬规则 6 记录）。
  - **现象**：`x:int` 等定型目标参与定长数组解构时 IL 不做类型检查；元组形态则在编译期抛宿主 `InvalidOperationException`，与解释器/VM 的语言错误不一致。
  - **待办**：IL 解构写回前按目标注解校验类型并抛语言错误。
  - **处置（2026-12-13 批次 21）**：`RestDestructuringRuntime.ValidateFixedTarget` 按注解调用 `TypeChecker` 校验；IL 在定长数组、元组、嵌套元组与剩余解构写回前统一预校验（`EmitValidateStagedTarget`），失败为可捕获 `TYPE_ERROR` 且不写入任何目标；元组目标先迁移 object 槽再取齐，避免 catch 后读到未初始化槽。探针 `/tmp/b22destrbad.old8` 三模式 `TYPE_ERROR` + 目标保留原值，`TypedDestructuringTypeCheckCrossModeTests` 9 例通过。

- [x] **顶层嵌套元组解构在前置语句后解析失败**
  - **来源**：2026-12-13 批次 20 解构代理发现（按硬规则 6 记录）。
  - **现象**：`a <- 1` 之后紧跟顶层 `(x, (y, z)) <- ...` 解析失败；同样的语句放在 `if`/`try` 体内可正常解析。
  - **待办**：检查顶层语句边界对以 `(` 开头的解构目标的判定。
  - **处置（2026-12-13 批次 21）**：`ExpressionParser.IsFollowingTupleAssignment` 改为从当前左括号起做深度配对，允许标识符、逗号与嵌套括号，要求配对右括号后紧跟 `<-`；支持 `(a, b)`、`(x, (y, z))` 与 `(x)`。探针 `/tmp/b22destr.old8` 三模式 `123`；回归 `ParserLineTerminationAndDeferScopeTests.NewLineParenAfterStatement_*` 2 例。

- [x] **分支作用域隔离的跨模式差异**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-CTL 控制流语法族探针。
  - **现象**：`if true { innerVar <- "in" }` 之后读 `innerVar`，解释器报 NAME_ERROR，IL/VM 泄漏为全局可见（输出 `in`）。对应 `SYN-CTL-003:branch_scope_isolation` 维度按「无三模式统一作用域契约」排除。
  - **待办**：统一分支体内新声明的可见范围（隔离或提升为全局，三模式一致）。
  - **处置（2026-12-13 批次 20）**：契约定为「以解释器为准的块作用域」——if/elif/else、while、for、for-in 体内首次声明的变量在语句后不可见，对已有外层绑定的赋值写穿。解释器补 else/while 子作用域；IL 用 `LocalManager.PushBlockScope`/`PopBlockScope` 在 if/while/for/for-in 体退出时移除新绑定；VM `BytecodeVisitor.Statements.ControlFlow` 走 `CompileIsolatedBody`（`EnterScope`/`LeaveScope`）。探针 `/tmp/b20scope1.old8`、`/tmp/b20scope2.old8` 三模式一致报未定义/未声明；回归 `CrossModeBlockScopeIsolationTests`（10 例）。

- [x] **非布尔条件判断的跨模式差异**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-CTL 控制流语法族探针。
  - **现象**：`if 1 { PrintLine("truthy") }` 在解释器静默判假（无输出、退出 0），IL/VM 判真执行分支；三模式均不报错。对应 `SYN-CTL-003:non_bool_condition_negative` 维度按「无统一负例契约」排除。
  - **待办**：明确非布尔条件语义（建议统一语言级类型错误）。
  - **处置**：与上方 `SYN-CTL-003` P2 条目同一问题，已裁决为语言级 `TYPE_ERROR` 并在三模式统一。

- [x] **循环外 break/continue 的跨模式差异**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-CTL 控制流语法族探针。
  - **现象**：顶层 `break`/`continue` 及函数体内 `break` 在解释器静默忽略并继续执行（退出 0），IL 抛 INVALID_OPERATION_ERROR、VM 抛不带语言错误码的 VmException。对应 `SYN-CTL-007:outside_loop_or_func_negative` 维度按「无统一负例契约」排除。
  - **待办**：三模式一致报语言级错误。
  - **处置**：与上方 `SYN-CTL-007` P2 条目同一问题，已前移到解析期统一抛 `SYNTAX_ERROR`。

- [x] **顶层 defer 的跨模式差异**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-ERR 异常与异步语法族探针。
  - **现象**：函数外 `defer PrintLine("d")` 在解释器/IL 静默忽略（只输出 body），VM 在程序结束时执行（输出 body 后追加 d）；均不报错。对应 `SYN-ERR-003:outside_function_negative` 维度按「无统一负例契约」排除。
  - **待办**：明确函数外 defer 语义（建议三模式一致报语法/语义错误）。
  - **处置（2026-12-13 批次 16）**：`ParserContext.FunctionScopeDepth` 记录函数/方法/lambda 函数体深度，`defer` 在深度 0 解析期报 `SYNTAX_ERROR`；`p3_defer` 三模式一致。见 batch16.md §2。

- [x] **async for 提前 break 时生成器 finally 清理的跨模式差异**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-ERR 异常与异步语法族探针。
  - **现象**：异步生成器内 `try { yield ... } finally { ... }`，消费者取到首个元素后 break：解释器不执行 finally 清理，IL/VM 执行。对应 `SYN-ERR-005:early_break_cleanup` 维度按「无统一清理契约」排除。
  - **待办**：统一提前退出时异步生成器的清理时机。
  - **处置（2026-12-13 批次 19）**：异步生成器形态在当前 HEAD 三模式已一致（`p2_asyncfor` 1/1/1）；实际可复现的差异是「同步生成器在 `async for` 中提前退出」——`AsyncForInStatementRuntimeExtensions.RunStandard` 的同步分支无任何清理，补 try/finally `generator.Dispose()`。探针 `/tmp/b19a/p2j_syncgen.old8` 三模式 `j:1`，新增 `GeneratorEarlyExitCleanupTests` 5 例。见 batch19.md。

- [x] **解释器无法在语言 try/catch 中捕获 Channel 宿主异常**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-ERR 异常与异步语法族探针。
  - **现象**：using 释放后的 `ChannelSend` 抛宿主 ArgumentException：解释器不进入语言 catch 直接崩溃，IL/VM 可捕获并继续（输出 normal-disposed/exc-disposed）。框架禁止把未识别宿主异常记为预期语言错误，故 `dispose_on_normal_and_exception` 与 `concurrency_resource_auto_dispose` 两个维度按「无三模式可断言契约」排除。
  - **待办**：解释器把资源 API 的宿主异常包装为语言异常，使 try/catch 行为与 IL/VM 一致。
  - **处置（2026-12-13 批次 23 复检）**：解释器已在批次 10 由 `Instance.GlobalFunctions.cs` 统一包装为 `INVALID_OPERATION_ERROR 调用全局函数 {名} 时发生错误: …`；当前 HEAD 探针 `/tmp/b23ch/main.old8`（using 释放后 `ChannelSend`）三模式都进 catch 并继续，`-f`/`-vm` 文本一致。IL 的 catch 文本仍为裸宿主消息（批 10 已记录的独立残余），另立条目跟踪。

- [x] **IL 全局函数宿主异常未走统一包装**
  - **来源**：批次 10 遗留与批次 23 复检（`/tmp/b23ch/main.old8`）。
  - **现象**：通道释放后的 `ChannelSend` 进入语言 catch 后，解释器/VM 文本为 `INVALID_OPERATION_ERROR 调用全局函数 ChannelSend 时发生错误: Channel ID 1 不存在`，IL 为裸 `Channel ID 1 不存在`（`RUNTIME_ERROR`/`ExceptionWrapper`）。
  - **待办**：IL 的全局函数调用点统一 try/catch，把非 `Old8Exception` 宿主异常包装为 `InvalidOperationError`（同解释器/VM 文案），语言异常原样重抛；需评估 `BaseGlobalFunction.GenerateIl` 的统一包装对全部全局函数与现有测试的影响。
  - **处置（2026-12-13 批次 24）**：新增 Runtime 侧 `GlobalFunctionIlBoundary`，全部带 IL 实现的全局函数统一经保护调用：非 `Old8Exception` 宿主异常包装为 `InvalidOperationError`（前缀 `调用全局函数 {名} 时发生错误: `），语言异常原样重抛；DynamicMethod 路径用同签名包装、MethodBuilder 路径走反射桥。回归 `GlobalFunctionHostExceptionWrappingIlTests`（5 例），证据见治理方案 test.md §8.59。

- [x] **同名函数遮蔽内置函数的跨模式差异**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-FN 函数语法族探针。
  - **现象**：`func PrintLine(x:string) -> void { }` 后调用 `PrintLine("hidden")`，解释器/IL 屏蔽内置（无输出），VM 仍调用内置（输出 hidden）；变量形式 `PrintLine <- ...` 三模式一致忽略局部变量、继续调用内置。对应 `SYN-FN-001:lexical_shadow_builtin` 维度按「无统一词法遮蔽契约」排除。
  - **待办**：明确用户声明与内置符号的解析优先级，三模式一致。
  - **处置（2026-12-13 批次 15）**：契约定为「用户函数优先于同名内置」；VM 两处调用发射（`BytecodeVisitor.Values.cs` 与 `BytecodeVisitor.Expressions.FunctionCall.cs`）改为仅在不存在同名用户函数时走原生调用。探针 `GetCurrentThreadId` 遮蔽三模式均 `99`、`ToInt` 遮蔽均 `77`、`PrintLine` 遮蔽三模式均无输出；变量形式保持原语义。回归 `CrossModeValueSemanticsTests.UserFunctionShadowsNativeFunction_AcrossAllThreeModes`。

- [x] **IL：递归的嵌套具名函数捕获外层局部变量报「变量未声明」**
  - **来源**：批次 14 验证解释器逃逸具名函数修复时的对照探针 `/tmp/b14_named_closure2.old8`。
  - **现象**：`func fact(n:int) -> object { offset <- 1; func go(k:int)->int { if (k<=1){ return offset }; return k * go(k-1) }; return go }` 在 `-f`/`-vm` 得到 `120`，`-il` 编译期报 `变量 'offset' 未声明`；若不递归则 IL 正常。
  - **待办**：IL 嵌套函数捕获扫描需覆盖递归自引用路径（先登记函数名再收集捕获），修复后补三模式回归。
  - **处置（2026-12-13 批次 15）**：`TryEmitNamedFunctionClosure` 去掉对自引用的提前放弃，自由名分析排除函数自身；需要捕获外层时先建共享捕获单元与委托槽位（`RegisterRecursiveSelfSlot`）再收集捕获，闭包完成后回填委托。探针三模式均 `120`，外层计数器写回 `15`→`21`，无捕获递归 `fib(10)=55` 不变。回归 `NestedRecursiveClosureCaptureTests`（3 例）。

  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-FN 函数语法族探针。
  - **现象**：函数内定义具名函数 `inner` 捕获外层局部 `x` 并作为返回值逃逸，调用时 f 报 NAME_ERROR（名称 'x' 未定义），IL/VM 返回 10。对应 `SYN-FN-003:escaping_named_closure` 维度按「无统一契约」排除。
  - **待办**：解释器为逃逸的具名函数保留捕获环境。
  - **处置（2026-12-13 批次 14）**：与上方「内层具名函数逃逸后写回外层局部」同一修复：`VisitFuncInit` 为嵌套具名函数建立闭包捕获，只读与可写捕获均保留；`makeReader` 逃逸后 `g()` 输出 10，三模式一致。回归 `InterpreterNamedClosureEscapeTests`。

- [x] **VM 静默忽略多余位置实参；泛型约束失败与 T() 构造三模式分歧**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-FN 函数语法族探针。
  - **现象**：`greet("a", "b")` 在 f/IL 报 ARGUMENT_ERROR，VM 正常返回 `Hi a`；违反 `where T: class/new()` 约束时 f 抛宿主 ArgumentException、IL 报 NAME_ERROR/编译错误、VM 报 METHOD_NOT_FOUND（消息不同）；`T()` 构造调用三模式均失败（f/IL NAME_ERROR 'T'，VM METHOD_NOT_FOUND）。对应缺参负例只断言三模式一致的 ARGUMENT_ERROR，多余实参与约束失败不作断言。
  - **处置（2026-12-12）**：三段分别落地——多余实参由 VM `NormalizeArguments` 上限校验修复；约束失败三模式统一 `TypeError`；`T()` 裁决为不支持并修订 Grammar §5.7 示例。回归见 `ExtraPositionalArgument_*`、`GenericConstraintViolation_*`。见 test.md §8.27。

- [x] **用户类扩展方法在解释器/IL 不可用**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-FN 函数语法族探针。
  - **现象**：`extension Box { func label() ... }` 后调用 `b.label()`，f/IL 报 INVALID_OPERATION_ERROR「无法找到类型 'Box'」，VM 正常返回 class；内置类型（int/string/list<T>）扩展三模式一致。对应 `SYN-FN-006:method_resolution_precedence` 维度以内置类型的覆盖行为覆盖（扩展 ToStr 覆盖内置，三模式一致）。
  - **待办**：f/IL 支持用户类扩展方法注册与解析。
  - **处置（2026-12-13 批次 20）**：扩展注册新增「语言类名」通道：解释器/IL 识别 `TypeTemplate` 后注册到 `InstanceMethodRegistry` 类名表并在类方法未命中时回退；VM 按 `BytecodeObjectInstance.ClassName` 在 VM 私有表登记与分派（沿基类链），内置类型扩展路径不变。探针 `/tmp/b20ext1.old8` 三模式 `plain/class/class!/hi!`；回归 `UserClassExtensionCrossModeTests`（2 例）。

- [x] **VM 不支持接口默认方法**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-OOP 类与面向对象语法族探针。
  - **现象**：接口方法带默认实现 `func hi() -> string { return "default" }`，实现类未覆盖时 VM 报 METHOD_NOT_FOUND_ERROR（类中未找到方法 'hi'），解释器/IL 返回 default。对应 `SYN-OOP-003:default_method_and_override` 维度以 VM 分层期望记录差异。
  - **待办**：VM 在分派失败时回退到接口默认实现。
  - **处置（2026-12-12 批次 11）**：与上条同源，编译期合并后默认方法直接进入类方法表；`SYN-OOP-003` 的 VM 分层期望已可改为与解释器/IL 相同（门禁复验）。

- [x] **VM 不展开父 mixin 的方法**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-OOP 类与面向对象语法族探针。
  - **现象**：`mixin Child extends Base` 后 `class User with Child`，调用继承自 Base 的 `baseTag()`：解释器/IL 正常，VM 报 METHOD_NOT_FOUND_ERROR。对应 `SYN-OOP-004:parent_mixin_inheritance` 维度以 VM 分层期望记录差异。
  - **待办**：VM 织入 mixin 时递归展开父 mixin 方法集。
  - **处置（2026-12-12 批次 11）**：与上条同源，父 mixin 记入元数据后运行期回退可查到父方法；`SYN-OOP-004` 的 VM 分层期望已可统一（门禁复验）。

- [x] **IL/VM 不支持泛型类静态成员访问**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-OOP 类与面向对象语法族探针。
  - **现象**：`class G<T> { static count:int <- 0 }` 后读写 `G.count`：解释器正常（特化共享计数=2），IL/VM 报 NAME_ERROR「变量 'G' 未声明」。对应 `SYN-OOP-005:static_member` 维度以 IL/VM 分层期望记录差异。
  - **待办**：IL/VM 解析泛型类名下的静态成员访问。
  - **处置（2026-12-13 批次 18）**：与 §P2 `SYN-OOP-005` 同源，一并修复；`SYN-OOP-005:static_member` 的 IL/VM 分层期望可移除。见 test.md §8.41。

- [x] **VM 多级继承链上 super 方法调用栈溢出**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-OOP 类与面向对象语法族探针。
  - **现象**：A←B←C 三层，`C.viaSuper()` 调 `super.viaSuper()`、B 再调 `super.viaSuper()`（各层拼接字符串）：解释器/IL 输出 A-super+B+C，VM 栈溢出崩溃。框架禁止把崩溃记为预期错误，`multi_level_inheritance` 维度用不含 super 的三层链覆盖。
  - **待办**：修复 VM 跨层 super 调用的分派目标。
  - **处置**：同 §8.6 的 `CallSuperMethod` 声明类定位修复，链式 `super` 输出 `A-super+B+C`；回归 `E2ExecutionIntegrityRegressionsTests.T146_*`。

- [x] **接口缺失实现三模式均不报错**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-OOP 类与面向对象语法族探针。
  - **现象**：`interface IReq { func need() -> string }` 后 `class Missing implements IReq { }` 可实例化且不报错，三模式都输出 after。对应 `SYN-OOP-003:missing_implementation_negative` 维度按「无负例契约」排除。
  - **待办**：实现类缺失接口方法时给出语言级错误（或明确允许并写入语法文档）。
  - **处置（2026-12-13 批次 17）**：契约定为「实例化允许、调用缺失实现报错」：仅声明方法不进成员表，调用时三模式统一 `METHOD_NOT_FOUND_ERROR`。`SYN-OOP-003:missing_implementation_negative` 可改为调用负例。见 test.md §8.40。

- [x] **泛型类约束失败抛宿主异常**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-OOP 类与面向对象语法族探针。
  - **现象**：`class NeedsRef<T> where T: class` 后 `NeedsRef<int>(5)`：三模式均抛宿主 ArgumentException（类型 'int' 不满足 class 约束），无语言级错误码；与 SYN-FN 泛型函数约束失败同源。对应 `SYN-OOP-005:constraint_failure_negative` 维度排除。
  - **待办**：同「VM 静默忽略多余位置实参；泛型约束失败与 T() 构造三模式分歧」条目，统一约束失败为语言级错误。
  - **处置（2026-12-13 批次 18 复测）**：探针 `/tmp/b18/constraint_class.old8` 三模式均为语言级 `TYPE_ERROR`「类型 'int' 不满足泛型参数 'T' 的 class 约束…」；解释器运行期（可被语言 catch 捕获），IL/VM 编译期。无需代码改动，本项已被前批收口。

- [x] **Match 无匹配分支的三模式错误形态不一致**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-PAT 模式与查询语法族探针。
  - **现象**：无 default 且无 case 匹配时，解释器抛 INVALID_OPERATION_ERROR（Match 表达式没有匹配的分支，值为: 5），IL 抛 RUNTIME_ERROR（NullReferenceException 消息），VM 抛无错误码的 VmException。语法文档 §4.9.5 仅说明会抛 InvalidOperationError，未给出可跨模式断言的契约。对应 `SYN-PAT-001:no_match_error` 维度按「无统一负例契约」排除。
  - **待办**：三模式统一为带错误码的语言异常（建议 INVALID_OPERATION_ERROR），并在 MODE_SUPPORT 记录。
  - **处置（2026-12-12）**：与上一条同一处修复：三模式统一 `INVALID_OPERATION_ERROR` 与消息「Match 表达式没有匹配的分支」；`SYN-PAT-001:no_match_error` 可恢复负例断言。见 test.md §8.28。

- [x] **Match case 绑定的作用域在解释器/VM 泄漏**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-PAT 模式与查询语法族探针。
  - **现象**：`x <- 100` 后 `match v { case x:int if x < 10 -> ... }`，解释器/VM 输出 x=4（绑定覆盖外层变量），IL 保持 x=100。语法文档 §4.9.6 规定「变量绑定作用域仅限于该 case」。对应 `SYN-PAT-001:binding_scope_isolation` 与 `SYN-PAT-002:shadowed_outer_and_captured_var` 维度排除。
  - **处置（2026-12-12）**：解释器守卫绑定改 `SetLocal`；VM 的纯变量/类型/元组/结构模式绑定全部进入分支 `EnterScope`/`LeaveScope`。`typeGuard(5)`、`aliasParam`、`tupleArm` 三模式一致。回归 `CrossModeValueSemanticsTests.TypeGuardAndCaseBindings_DoNotWriteThroughOuterVariables` 与 `TupleMatchBindings_DoNotLeakOnFailedOrSuccessfulArms`。见治理方案 test.md §8.16。

- [x] **VM 带 guard 的 match 在非 int 实参上崩溃（2026-12-12 已修复）**
  - **处置**：与「类型模式守卫在类型不匹配时求值栈为空」同一根因（守卫失败分支未补 false），同一补丁修复；`judge("no")` 在 VM 返回 `0`，`first_match_order` 无需再限定 int 实参。回归 `VMMatchGuardStackRetainedTests`。证据见治理方案 test.md §8.2。
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-PAT 模式与查询语法族探针。
  - **现象**：`case n:int if n > 10 ->` 所在 match 以 double 0.5 调用时，解释器/IL 返回 other，VM 抛 STATE_ERROR「求值栈为空：指令 JumpIfTrue…」。框架禁止把崩溃记为预期错误，first_match_order 用例改用 int 实参覆盖。
  - **待办**：VM 生成 guard 分支时保证类型不匹配路径也有确定值，避免求值栈失衡。

- [x] **惰性推导式提前退出时解释器不执行来源生成器的 finally**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-PAT 模式与查询语法族探针。
  - **现象**：`(x for x in src())` 消费到第二个元素后 break，来源生成器 `try { yield ... } finally { trace.Add("fin") }`：解释器 trace=0，IL/VM trace=1。对应 `SYN-PAT-004:early_exit_cleanup` 维度以解释器分层期望（0）记录差异。
  - **待办**：解释器在惰性管道提前终止时释放上游生成器并执行 finally。
  - **处置（2026-12-13 批次 19）**：`InterpreterVisitor.Values.cs` 的 `EnumerateGeneratorForLazySequence` 改为 try/finally `generator.Dispose()`（Completed 时为 no-op，不会重放 finally）。探针 `/tmp/b19a/p1_lazy.old8` 三模式 `1`；移除 `SYN-PAT-004-D1` 的解释器 `0` 分层期望，PatternQuery 29/29 通过。

- [x] **同步生成器在异步生成器上下文中的 `async for` 清理与计数跨模式差异**
  - **来源**：批次 19 生成器清理代理发现（按硬规则 6 记录）。
  - **现象**：`async for` 迭代**同步**生成器且外层处于异步生成器上下文（`RunWithGeneratorContext` 把 `GeneratorLangValue` 路由到列表分支）时，`-f` 输出 `0`，IL/VM 输出 `cleanup` + `30`。
  - **待办**：统一该组合的枚举与 finally 清理语义。
  - **处置（2026-12-13 批次 20）**：`RunWithGeneratorContext` 把 `GeneratorLangValue` 实例缓存在 `AsyncStreamCache`，新增 `RunGeneratorContextSyncGenerator` 逐次推进同一实例，并按异步流/异步生成器分支同样的方式处理 `LoopStates` 与 `ExecutionPath`（首个/恢复进入时清空路径、循环体 yield 时把路径指回语句本身），完成/break/异常时释放实例并执行语言 `finally`。探针 `/tmp/b19x/genctx.old8`、`genctx2.old8`、`genctx5.old8` 三模式均 `cleanup / total=60`，`genctx2` 恢复迭代为 `x=10/20/30`。回归 `GeneratorEarlyExitCleanupTests.AsyncFor_SyncGeneratorInsideAsyncGenerator_ConsumesAllValues`。

- [ ] **IL 异步生成器在 xUnit 同进程连续编译时偶发提前结束**
  - **来源**：批次 20 验证同步生成器恢复迭代时发现（按硬规则 6 记录）。
  - **现象**：`async func outer()` 内 `async for v in produce()` 且循环体 `yield` 的形态，在同进程先编译并运行另一段 IL 程序后再运行该程序，`-il` 约 1/3 概率只消费首个值（`total=10`）；单独运行该测试、或 CLI 连续 20 次运行同一 `.old8`，均 20/20 正常。
  - **待办**：排查 `IlAsyncGeneratorStream`/`IlSyncGenerator` 在同进程多次编译运行时的状态串扰（重点 `IlAsyncYieldEmitter` 的 `_hasYielded`/`_resumeTcs` 与线程池可续体），确认是否影响生产场景。
  - 复检（2026-12-13 批次 49）：按原形态新增 `AsyncGeneratorSameProcessProbeTests`（`[Collection("Sequential")]`，单测内先编译执行简单 IL，再编译执行 `async for`+`yield` 管线并断言消费数=10），完整测试进程重复运行 10 次全部通过，合计 200 组、400 次 IL 编译，无 `total≠10`。未复现，保留测试作为回归守卫；保持未勾选，证据见治理方案 `test.md §8.83`。
  - 复检（2026-12-13 批次 50）：在批次 49 代码基线（含 V1 mixin 修复）上，把该测试作为独立测试进程连续运行 10 次，10/10 通过，再合计 200 组、400 次 IL 编译无 `total≠10`。累计批次 49/50 共 20 个进程、400 组/800 次编译均通过，仍未复现；保持未勾选，证据见 `test.md §8.84`。

- [x] **同步生成器的 `async for` 分支不重置 `BreakFlag`**
  - **来源**：批次 19 生成器清理代理发现（按硬规则 6 记录）。
  - **现象**：`AsyncForInStatementRuntimeExtensions` 的同步生成器分支在 break 后未复位 `BreakFlag`，可能泄漏到外层循环，导致外层循环提前退出。
  - **待办**：退出同步生成器 `async for` 时复位 `BreakFlag`。
  - **处置（2026-12-13 批次 20）**：`RunStandard` 的同步生成器分支与 ILangList 分支在 break 后先复位 `BreakFlag`（与其余分支一致）。探针 `/tmp/b19x/breakflag.old8`（3 次外层迭代各执行一次 break 的 `async for`）三模式 `total=3 / r=3`；回归 `GeneratorEarlyExitCleanupTests.AsyncFor_BreakOverSyncGenerator_DoesNotLeakBreakFlagToOuterLoop`，该类 6/6 通过。

- [x] **IL 的 group join 分组对象不暴露 Length/Count 成员**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-PAT 模式与查询语法族探针。
  - **现象**：`join b in ... on ... into g` 后 `g.Length`（或 `g.Count()`）：解释器/VM 正常（如 12/20），IL 报 INVALID_OPERATION_ERROR「类型 LangValueType 没有属性 Length」或「方法 'Count' 未找到」。对应 `SYN-PAT-005:join_and_group_join` 维度以 IL 分层期望记录差异。
  - **待办**：IL 的分组结果对象对齐解释器/VM 的为长度/计数成员。
  - **处置（2026-12-12 批次 11）**：`DotOperatorILHelper` 对静态类型 `LangValueType` 的 `Length`/无参 `Count()` 生成运行期回退（`ILangList` 取 `GetLength()`，否则抛与解释器一致的 `AttributeError`），类型推断同步为 `int`。三模式 `[0,1,0,2]` 一致，回归 `IlTodoBatch11RegressionTests`（7 例），见 test.md §8.33。补记：门禁恢复 `SYN-PAT-005-N2` 覆盖时发现 `a * 10 + g.Length` 走原生整数加法出垃圾值，根因是推断对 `LangValueType` 算术返回 `int` 而发射返回 `LangValueType`；推断已对齐，见 test.md §8.34。

- [x] **VM：`group ... by ... into g` 的 `g.Length` 报 `BytecodeObject 没有属性 Length`**
  - **来源**：批次 11 IL 子代理探针（`/tmp/o8probe-b11`）。
  - **现象**：`group x by x % 2 into g select g.Length`：解释器/IL 正常，VM 报 `BytecodeObject 没有属性 Length`；join/group join 的结果不受影响。
  - **处置（2026-12-12 批次 12）**：VM 字典属性访问对 `Length`/`Count` 返回条目数（与解释器 `DictionaryLangValue.Dot` 一致），其余字段名再查键。三模式 `[2, 2] / [2, 2] / [2, 1]`，join/group join 组值回归 `GroupJoin_GroupValueStillExposesLength`，见 batch12.md §1。

- [x] **模块导入后全局变量作用域不一致**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-MOD 模块与类型语法族探针。
  - **现象**：`import "./modhelper.old8"` 后直接 PrintLine(helpValue)：解释器/IL 输出模块内全局变量值 21，VM 报 NAME_ERROR「名称 'helpValue' 未定义」。语法文档未规定导入模块的全局变量是否进入当前作用域。对应 `SYN-MOD-001:scope_isolation` 维度按「无统一作用域契约」排除。
  - **待办**：明确 import 的名称可见性（建议只导出显式 import 的名称），三模式一致。
  - **处置（2026-12-13 批次 40）**：裁决为「普通 `import "mod"` 提升模块导出（含顶层变量），同名按导入顺序后者覆盖；选择性导入按导入时刻的值拷贝到别名；模块别名成员按各自模块快照解析」。实测 VM 的变量提升现状已一致（`21/42`），本轮实际修复的是 IL 模块别名成员串味：`a.f()/b.f()/a.payload/b.payload` 修复前 `20 20 20 20`，修复后三模式 `10 20 10 20`。IL 记录每个别名的导出快照（`ModuleAliasExports`、`FileModuleExports.Variables/VariableTypes`），`DotOperatorILHelper` 按别名查快照。回归 `ModuleImportScopeCrossModeTests` 6 例，见 batch40.md §2、test.md §8.75。

- [x] **IL：任一函数内的 `const` 声明会让其他函数的同名局部被判「未声明」**
  - **来源**：批次 15 复核解构探针时发现（与解构改动无关，按硬规则 6 记录）。
  - **现象**：`func first() { a <- 1; PrintLine(a.ToStr()) }` + `func other() { a : const <- 1 }` 在 `-il` 编译期报「变量 'a' 未声明」，指向 `first`；`-f`/`-vm` 正常（`first=1`/`other=1`）。只保留一个函数时正常。
  - **待办**：IL 的只读名字登记按作用域隔离，不能跨函数泄漏。
  - **处置（2026-12-13 批次 16）**：`DeletionAnalysis` 的全局只读名登记改为 `LocalManager.ReadonlyNames`/`InheritedReadonlyNames` 按函数实例隔离（捕获时继承、遮蔽时过滤）；VM 捕获栈同步快照。`p8_constleak` 三模式 `first=1`，`gconst/lconst/tconst/closure_const` 三模式一致。见 batch16.md §2。

- [x] **IL 重复 import 不幂等**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-MOD 模块与类型语法族探针。
  - **现象**：同一文件被 import 两次，模块体 `PrintLine("loaded")` 在解释器/VM 只执行一次，IL 执行两次。对应 `SYN-MOD-001:nested_and_repeated_import_idempotent` 维度以 IL 分层期望记录差异（嵌套 import 三模式一致）。
  - **处置（2026-12-12 批次 12）**：模块缓存命中时改为 `GenerateImportIl(includeBody: false)`，只发射符号绑定不重放模块体。三模式均 `loaded/21/main`，`SYN-MOD-001-N2` 的 IL 覆写已删除；回归 `CrossModeValueSemanticsTests.DuplicateImport_RunsModuleBodyOnceAcrossAllThreeModes`，见 batch12.md §8。

- [x] **VM 的 JavaScript extern 未剥离 "js:" 前缀**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-MOD 模块与类型语法族探针。
  - **现象**：`extern "js:mod.js" { ... }` 在解释器返回 12，IL 明确拒绝，VM 按字面路径找 `.../js:mod.js` 并抛宿主 FileNotFoundException（改为 "mod.js" 则按普通文件解析）。框架禁止把宿主异常记为预期错误，JS extern 的三模式契约未建立。
  - **处置（2026-12-12 批次 12）**：VM 的 `ExternFunctionWrapper` 剥离 `js:` 前缀，相对路径按源文件目录解析（无源文件退回基目录），脚本缺失抛语言错误；IL 仍按既有契约编译期拒绝。`-f`/`-vm` 均 `12`，回归 `VMBatch12RegressionTests`，见 batch12.md §2。

- [x] **IL / VM：`catch` 变量读取 `.Message` 与解释器不一致**
  - **来源**：批次 12 撰写跨模式回归时顺带探测（`/tmp/batch12/catcherr.old8`、`catchmsg.old8`）。
  - **现象**：
    - 语言异常 `try { x <- 1 / 0 } catch (e) { PrintLine(e.Message) }`：解释器输出 `[ZERO_DIVISION_ERROR] 除零错误`；
      IL 报 `RUNTIME_ERROR: Member 'Old8Lang.Compiler.Helpers.ExceptionWrapper.Message' not found.`；
      VM 输出 `除零错误`（无错误码前缀）。
    - `throw "boom"` 后 `e.Message`：解释器 `boom`；IL `Member 'System.String.Message' not found.`；VM `ATTRIBUTE_ERROR 类型 'String' 没有属性 'Message'`。
    - 批次 14 补充：`e.ErrorCode` 与 `.Message` 同源，IL 报 `Member 'Old8Lang.Compiler.Helpers.ExceptionWrapper.ErrorCode' not found.`（探针 `/tmp/b14b/task_fault.old8`）。
  - **影响**：按 `e.Message` 断言的跨模式用例只能按模式覆写，暂不纳入 Conformance。
  - **待办**：确定 catch 变量的统一语言形态（包装值还是原值），补齐 `.Message`（及错误码）成员使三模式一致。
  - **进展（2026-12-13 批次 15）**：`ExceptionWrapper` 补齐 `Message`/`ErrorCode` 成员后 IL 不再报「成员缺失」；但 `1/0` 在 IL 仍抛宿主 `DivideByZeroException`（`msg=Attempted to divide by zero.`、`code=` 空），解释器 `msg=[ZERO_DIVISION_ERROR] 除零错误`、VM `msg=除零错误`，三模式文本与错误码仍不一致；`throw "boom"` 后 `e.Message` 在 IL/VM 仍不可用。未收口。
  - **处置（2026-12-13 批次 17）**：catch 绑定统一为原值/语言错误对象：`1/0` 三模式 `msg=除零错误`、`code=ZERO_DIVISION_ERROR`；`throw "boom"` 的 `.Message` 三模式统一 `ATTRIBUTE_ERROR`（字符串不是错误对象）。`-f` 的 `ATTRIBUTE_ERROR` 消息仍带 `StringLangValue` 类型名，另记新条目。见 test.md §8.40。

- [x] **IL 允许 int 变量接受 double 赋值**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-MOD 模块与类型语法族探针。
  - **现象**：`y:int <- 2.5`：解释器报 TYPE_ERROR，VM 报 VmException 类型不匹配，IL 静默接受并输出 2.5。`x:int <- "s"` 三模式都报错，因此 type_mismatch_negative 只覆盖字符串用例。
  - **处置（2026-12-12 批次 12）**：IL 赋值兼容判断收窄为只允许 `int → double` 提升，反向需要显式 `as int`。三模式 `caught=1`，回归 `CrossModeValueSemanticsTests.IntAnnotationOnDoubleLiteral_IsRejectedAcrossAllThreeModes`，见 batch12.md §9。

- [x] **扩展方法覆盖内置原生方法，与文档优先级相反**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` R3 SYN-FN 扩展方法族探针。
  - **现象**：`extension string { func ToStr() -> string { return "ext" } }` 后 `"x".ToStr()` 三模式均返回 `ext`；`Docs/Old8Lang_Grammar.md` §5.6 规定「扩展方法的优先级低于类型本身定义的方法」。该覆写还注册进全局 `InstanceMethodRegistry`，进程内会污染后续用例（实测导致 35 个历史用例失败），因此 `SYN-FN-006:method_resolution_precedence` 维度排除，未纳入默认套件。
  - **处置（2026-12-13 批次 21）**：调用点「原生优先、扩展兜底」：`InstanceMethodRegistry.ResolveMethodByArity(..., includeExtensions:false)` 只解析原生方法，解释器/IL/VM 均在原生未命中后再查扩展；`ExtensionMethodOverloadGroup.HasNativeOverload` 与 `UnregisterExtensionMethods(Type)` 提供按类型回收。`BytecodeExtensionMethod.IsExtensionMethod` 改为 true，VM 包装器不再被当成原生方法。探针 `/tmp/b21extprec.old8`（`extension list { func Count() -> int { return 999 } }`）三模式均输出 `3`；`ExtensionMethodPrecedenceTests` 3 例通过，`SYN-FN-006:method_resolution_precedence` 维度恢复覆盖（conformance 996 通过）。

## 测试职责收敛验收中发现的文档缺口（2026-12-12）

- [x] **入口索引存在失效链接（2026-12-12 已修复）**
  - **处置**：`AGENTS.md` 的 ROADMAP 链接改为 Todo 分阶段治理方案；`Docs/MODE_SUPPORT.md` 改为统一待办清单；`Docs/README.md` 移除不存在的 12-07 方案链接并改指治理方案。`grep` 复核无残留。证据见治理方案 test.md §7。
  - **来源**：`changes/2026-12-08-测试职责收敛与去重方案/` 收尾链接校验。
  - **现象**：`AGENTS.md` 指向的 `Docs/ROADMAP.md` 不存在；`Docs/README.md` 指向的 `changes/2026-12-07-Todo确定性缺口修复方案/spec.md` 在 `changes/` 与 `archive/` 下均找不到。
  - **待办**：补回 ROADMAP 或移除索引项；确认该 Todo 缺口方案的去向并修正链接。

## 测试并行安全（2026-12-12）

- [x] **`.gitignore` 仍忽略迁移前的包夹具 DLL 路径**
  - **来源**：T268 脚本根路径修复时顺带发现。
  - **现象**：`.gitignore` 第 17–18 行仍写 `TestFiles/TestProjects/...dll`，迁移到 `tests/TestFiles/Integration/Projects/` 后该规则不再命中，`prepare-dlls.sh` 生成的 DLL 可能被误提交。
  - **处置（2026-12-12 批次 13）**：删除失效的旧路径规则，只保留 `tests/TestFiles/Integration/Projects/*/packages/OldLib/dll/` 并更新脚本路径注释；`git ls-files '*.dll'` 为 0，现有夹具产物未被跟踪。

- [x] **`Backends/Compiler/Exceptions/ErrorPropagationTests.ErrorPropagationThroughAsync` 无串行集合却改写全局 `Compiler.IlVerificationEnabled`（2026-12-12 已核销）**
  - **处置**：该文件在当前版本已不存在；全仓写入者复核后确认开关由 `AsyncLocal<bool?>` 承载（`IlCompilerOptions`），不同测试/任务的异步上下文互不影响。新增 `IlVerificationIsolationTests` 用两个交错上下文验证隔离（静态 bool 会失败），并置于 `Sequential` 集合。证据见治理方案 test.md §7。
  - **来源**：去重审计阅读该文件时发现。该 Fact 在编译前后把进程级静态开关置 `false/true`，
    但类未标 `[Collection("Sequential")]`，Backends 程序集未关闭并行；与其他编译用例并发时可能让他人
    跳过 IL 验证或反向继承 `false`。
  - **待办**：为该测试加串行集合，或改为局部配置/`try-finally` 恢复；并在全仓排查其他直接改写该静态开关的测试。

## 测试职责收敛验收中发现的运行时问题（2026-12-12）

- [x] **解释器 `Thread.Then` 用调用方管理器在后台线程执行 continuation，与主线程作用域操作竞争（2026-12-12 已修复）**
  - **处置**：`ThreadThenMethod` 在注册时克隆管理器，后台 continuation 的冻结与执行全部使用克隆，主线程作用域栈不再被并发压弹；受控交错探针修复前 5 次出现 1 次 `NAME_ERROR 'acc' 未定义`，修复后 20 次 0 失败。回归 `ThreadThenScopeIsolationRetainedTests`。证据见治理方案 test.md §8.4。附带缺口（continuation 返回 void 线程的结果传播）仍需单独处理。
  - **来源**：`changes/2026-12-08-测试职责收敛与去重方案/` 的三平台验收。GitHub Actions macOS 完整档
    （run 48938724795，commit d4d3b572）Conformance 用例 `API-INS-THR002-N1` 偶发失败：解释器在
    `t7.Cancel()` 处报 `NAME_ERROR 名称 't7' 未定义`，同源 `t6.Start()` 之后的 continuation 仍在后台运行；
    本地 macOS 连续 10 轮未复现，IL/VM 同用例通过。
  - **根因定位**：`ThreadThenMethod.ExecuteInternal` 把 `thread.ExternalManager`（主解释器共享管理器）传给
    `continuation.Run(capturedManager, args)`，该调用发生在 `Then` 的后台线程；主线程同时在该管理器的
    作用域栈上执行赋值/查找，形成数据竞争（作用域压栈/弹栈与读取并发）。
  - **影响**：解释器线程组合 API（`Then` 等）与主线程交错执行时作用域不可靠；单线程顺序使用正常。
  - **待办**：为 `Then` continuation 提供独立克隆管理器或为作用域栈加并发保护，与 VM/IL 的隔离语义对齐，
    补三模式回归；在此之前 Conformance 的 THR001/THR002 显式 `Join` 等待 continuation 完成后再继续，
    以保持契约用例确定性（期望输出不变）。
  - **附带缺口（2026-12-13 已修复）**：`ThreadLangValue.Then` 在 continuation 返回 `spawn(void函数)` 时于结果传播处调用
    `VoidLangValue.GetValue()` 抛 `INVALID_OPERATION_ERROR`；此前用例未 `Join`，异常被静默吞掉。
    现结果传播改为保留空结果（`SetResult(null)`），`Join` 返回 void 值，三模式一致为「类型 `Value`、文本为空」；
    回归 `ThreadThenVoidResultCrossModeTests`。Conformance 的 THR 用例保持不变（continuation 返回 int 线程）。
  - **同源遗留（未修，实测记录）**：`ThreadLangValue.WithTimeout` 仍用 `Join().GetValue()` 传播结果，void 线程下解释器抛
    `INVALID_OPERATION_ERROR`（`-il` / `-vm` 正常）；`spawn(...).Retry(n)` 在解释器报「Retry 只能用于函数调用」，IL/VM 可用。
    另解释器对 continuation 形参做类型校验：`Then((r:int) -> …)` 在 continuation 收到 void 时报 `TYPE_ERROR`，IL/VM 不校验。
    以上均为既有三模式差异，未纳入本次修改范围。

- [x] **VM 外部互操作的 long 参数/返回值在 Windows 上被截断**
  - **来源**：`changes/2026-12-08-测试职责收敛与去重方案/` 三平台验收。GitHub Actions Windows 完整档
    （run 48940822491，commit d4d3b572）`Old8Lang.Tests.VirtualMachine.Extern.VMExternConventionTests.ExternLongArgumentAndReturn_ConvertsCorrectly`
    期望 `1234567890123`、实际 `1912276171`；Linux/macOS 同用例通过。
  - **状态**：已在 `tests/Catalog/known-defects.json` 登记平台限定基线 `DEF-WIN-EXTERN-LONG-IL`（`platforms: ["win32-amd64"]`），
    pr 门禁按 KnownFailure 列出，strict 档仍失败；不计为产品正确性通过。
  - **待办**：核对 Windows 调用约定下 long 的栈/寄存器宽度与转换路径，修复后移除该基线。
  - **处置（2026-12-13 批次 49）**：缺陷在用例而非封送路径。`ExternFunctionWrapper.InvokeNativeDll` 按 `typeof(long)` 生成委托，栈/寄存器宽度正确；Windows 是 LLP64，`msvcrt!labs` 的 C `long` 只有 32 位，把 64 位实参截断成低 32 位（`1912276171` 即 `1234567890123` 的低 32 位）。用例改用跨平台 64 位的 `llabs`（Windows 上位于 `ucrtbase.dll`），并移除 `DEF-WIN-EXTERN-LONG-IL` 基线（`entries` 清零）。macOS 针对性回归 16/16 通过；Windows 主机在本仓库不可用，Windows CI 上的实际结果待下次三平台验收确认。

- [x] **VM：嵌套元组字面量的深层索引失效**
  - **来源**：`changes/2026-12-08-测试职责收敛与去重方案/` 批次 2（Compiler/Collections）去重探针
    `/tmp/o8_probe_col_batch2.old8`：`nestedT <- ((1, 2), 3); nestedT[0][0]`。
  - **现象**：`-f`/`-il` 输出 `1`；`-vm` 在 `nestedT[0][0]` 处抛
    `[TYPE_ERROR] 无法对类型 Int 执行索引访问`（内层元组被摊平成 Int）。同一探针其余行为三模式一致。
  - **影响**：Conformance 暂不收录嵌套元组深层索引断言；批次 2 仅保留单层大元组与普通嵌套集合。
  - **待办**：检查 VM 元组字面量的宿主表示与索引取值路径，修复后补三模式回归并回填 Conformance。
  - **处置（2026-12-12 批次 13）**：VM 元组构造登记直接元素，索引/计数/切片/显示按登记形状解码，未登记的外部元组才回退旧启发式。三模式 `((1,2),3)` 的 `[0][0]`/`[0][1]`/`[1]`/`Count()` 均为 `1/2/3/2`，`(((1,2),3),4)[0][0][1]` 为 `2`。回归 `VmBatch13TupleAndStringTests`，见 batch13.md §5。

- [x] **解释器/VM：`:dict <- {}` 注解空字典字面量被当作 list 拒绝**
  - **来源**：同批次去重探针 `/tmp/o8_probe_col_pipeline.old8`：`annotated:dict <- {}`。
  - **现象**：`-f`/`-vm` 报 `[TYPE_ERROR] 类型不匹配: 期望 dict，但得到 list`；`-il` 接受并得到空字典。
    现有 `EmptyDictionaryWithAnnotation` 因此只在 IL 测试中存在。
  - **影响**：Conformance 的字典契约改用 `dict()` 构造；该 IL 断言在批次 2 保留为 IL 机制测试，待三模式对齐后迁移。
  - **处置（2026-12-12 批次 12）**：`dict` / `dictionary` 统一视为同一注解（含 `?` 后缀）；仅当「注解要求字典且字面量为空 `{}`」时补全为空字典——解释器在赋值点转换，VM 直接发射 `NewDict 0`，IL 既有静态判定不变；非空字面量与变量不做转换。三模式 `0 / 1|1 / 0`，回归 `CrossModeValueSemanticsTests.DictAnnotationOnEmptyBraces_YieldsDictionaryAcrossAllThreeModes`，见 batch12.md §10。

- [x] **三模式非布尔条件真值不一致（`if 0` / `if ""`）**
  - **来源**：`changes/2026-12-08-测试职责收敛与去重方案/` 批次 3 去重探针 `/tmp/b3probes/truthy.old8`。
  - **现象**：对同一段 `if 0 {…} else {…}`、`if 1`、`if ""`、`if "hello"`：
    `-f` 得 `zero-false,one-false,empty-false,nonempty-false`；`-il` 得 `zero-false,one-true,empty-true,nonempty-true`；
    `-vm` 得 `zero-false,one-true,empty-false,nonempty-true`。三模式四个分支结果两两不同。
  - **影响**：MODE_SUPPORT 未登记该差异，Conformance 不把任何一端的输出录为正确快照；
    批次 3 的 `Compiler/Statements/ConditionalTests` 真值用例仅断言“有结果、不抛异常”。
  - **待办**：裁决非布尔条件的统一真值契约（建议与 `??` 的 null 语义及 MODE_SUPPORT 第 72 行一致），
    三端对齐后补 Difference/Common 契约并回填 `SYN-CTL-003:non_bool_condition_negative`。
  - **处置**：同 `SYN-CTL-003` 裁决，所有非布尔条件（`if 0`/`if 1`/`if ""`/`if "hello"`）统一报 `TYPE_ERROR`，不再有真值差异。

- [x] **VM 泛型接口约束 `where T: IComparable` 拒绝 int，与 MODE_SUPPORT「三模式均支持接口约束」冲突**
  - **来源**：同批次探针 `/tmp/b3probes2/g_comparator.old8`、`g_recursive.old8`、`/tmp/b3probes/safedivide.old8`。
  - **现象**：`func max<T>(a:T,b:T) -> T where T: IComparable` 调用 `max<int>(10,20)`，`-f`/`-il` 正常输出
    `20`；`-vm` 抛「类型 'int' 不满足泛型参数 'T' 的类型约束 'IComparable'」。`safeDivide<int>`、`factorial<int>` 同样失败；批次 5 探针中 `func compare<T>(a:T,b:T) -> int where T: comparable` 也对 `int` 实参报同一错误（`/tmp/b5probe/generic.old8`）。
  - **影响**：`Compiler/Functions/GenericFunctionTests` 中 IComparable 约束的六个方法（比较器、可空除法、递归、
    list 高阶、组合、重载）暂不删除，等待裁决；Conformance 仅收录同模式一致的无约束泛型用例。
  - **处置（2026-12-12）**：根因是内建约束匹配区分大小写，`IComparable` 未命中 `comparable` 白名单。`BytecodeVisitor.SatisfiesBuiltInConstraint` 先做 `ToLowerInvariant`，`IComparable` 对 `int`/`long`/`double`/`string` 等标量放行。回归 `CrossModeDefectsRetainedTests.BuiltInComparableConstraint_AcceptsScalarTypeArgumentsInAllModes`。见 test.md §8.27。

- [x] **VM 泛型高阶函数接收 lambda 实参时编译失败：不支持非常量默认参数表达式**
  - **来源**：同批次探针 `/tmp/b3probes2/g_list.old8`。
  - **现象**：`filterList<T>(list:list<T>, predicate:(T) -> bool)` 以 `(x:int) -> x % 2 == 0` 调用，
    `-f`/`-il` 输出 `[2, 4, 6],[4, 16, 36]`；`-vm` 在字节码编译期报
    「虚拟机模式不支持非常量默认参数表达式: LambdaExpression」。
  - **影响**：该行为暂留在 `Compiler/Functions/GenericFunctionTests.GenericListOperations`，未迁入 Conformance。
  - **处置（2026-12-12）**：VM 形参解析先按类型注解识别函数类型（泛型形参组合成全泛型函数类型），再判断默认值表达式，lambda 实参不再被误当默认值。回归 `CrossModeDefectsRetainedTests.VmGenericHigherOrderFunction_AcceptsLambdaPredicate`。见 test.md §8.27。

- [x] **VM 函数重载分派忽略非泛型专用重载**
  - **来源**：同批次探针 `/tmp/b3probes/overload.old8`。
  - **现象**：同时声明 `process<T>(value:T)`、`process(value:int)`、`process(value:string)` 后，
    `-f`/`-il` 输出 `generic: 42,int: 42,generic: test,string: test`；`-vm` 输出
    `generic: 42,generic: 42,generic: test,generic: test`（显式/推断实参都命中泛型版本）。
  - **影响**：Conformance 不收录该断言，`Compiler/Functions/GenericFunctionTests.GenericFunctionOverloading` 暂保留。
  - **待办**：对照 MODE_SUPPORT §6 未登记重载差异，需裁决 VM 分派优先级（专用优先还是泛型优先）后统一三端。
  - **进展（2026-12-12）**：本批未改。问题定位在 `BytecodeVisitor.Statements.Definitions.cs` 按裸名去重与 `BytecodeCompiler` 的泛型优先解析，涉及 5-8 个文件与字节码格式，需先定优先级契约，留待专项处理。
  - **处置（2026-12-13 批次 19）**：契约定为「参数静态类型精确匹配的非泛型重载优先，未命中再回落泛型」。`BytecodeCompiler` 按「名称+参数类型」登记顶层重载索引，`BytecodeVisitor` 的声明去重改为完整签名、调用处先查专用重载再走泛型兜底（`Values` / `Expressions.FunctionCall` 两条路径）。探针 `/tmp/b19d/overload.old8` 三模式 `generic: 42/int: 42/generic: test/string: test`，`dedicated_only.old8` 三模式 `int: 7/string: hi/two: 5`；回归 `VMBatch19OverloadDispatchTests` 2 例。无字节码格式变更。
  - **边界**：实参无编译期类型证据（未标注变量、复合表达式）仍走泛型/名字优先路径。

- [x] **IL 专用重载对 double 实参误选 int 重载**
  - **来源**：批次 19 VM 重载代理发现（按硬规则 6 记录）。
  - **现象**：`process<int>` 泛型 + `process(int)` + `process(string)` 并存时调用 `process(3.14)`，`-il` 输出 `int: 3`，`-f`/`-vm` 输出 `generic: 3.14`。
  - **处置（2026-12-13 批次 21）**：IL 重载候选打分（精确匹配 4 / 可赋值 2 / 装箱 object 1 / 无损数值放宽 1 / 有损收窄 -1），double 实参不再落到 int 重载；无匹配时运行期 `TYPE_ERROR` 而非截断。探针 `/tmp/b21ovl2.old8` 三模式 `generic:3.14`，`/tmp/b21gcall_bad.old8` 三模式 `TYPE_ERROR`（IL 不再报 IL001）；`OverloadResolutionByArgumentTypeTests` 5 例通过（含 VM）。

- [x] **解释器显式泛型调用要求泛型声明在首位**
  - **来源**：批次 19 VM 重载代理发现（按硬规则 6 记录）。
  - **现象**：同名函数中泛型声明不在第一个时，`process<int>(42)` 在 `-f` 报 `INVALID_OPERATION_ERROR 函数 process 不是泛型函数`，`-il`/`-vm` 正常。
  - **处置（2026-12-13 批次 21）**：`InterpreterVisitor.Values.cs` 的 `ResolveExplicitGenericFunction` 扫描 `manager.ImportInfos` 中同名且泛型元数与实参匹配的声明，声明顺序不再影响显式泛型分派。探针 `/tmp/b21gcall_b.old8`（非泛型声明在前）三模式 `B explicit<int>(42) = generic:42 / B plain(7) = int:7`；`ExplicitGenericOverloadResolutionTests` 6 例通过。

- [x] **Runtime 并发测试偶发拖垮测试宿主**
  - **来源**：批次 19 VM 重载代理运行 Runtime 项目时发现（按硬规则 6 记录）。
  - **现象**：`NativeCollectionWriteTests.ConcurrentRemoveAtAndAdd_ThenSequentialAdd_NoCorruption` 后台线程 `RemoveAt` 索引竞争，偶发让测试运行中止（未记为失败）。
  - **处置（2026-12-13 批次 20 门禁）**：后台线程原只捕获宿主 `ArgumentOutOfRangeException`，而 `ExecuteInVM` 会把越界包装成语言层 `InvalidOperationError` 并逃逸出线程，导致进程中止。改为同时捕获两者；单用例连续 5 次与全量门禁均不再中止。

- [x] **解释器：泛型函数经 `function` 形参返回参数化 lambda 时类型误判 TYPE_ERROR**
  - **来源**：同批次探针 `/tmp/b3probes/compose.old8`。
  - **现象**：`func compose<T,U,V>(f:function, g:function) -> function { return (x:T) -> f(g(x)) }` 后调用
    `compose<int,int,int>(multiply2, add5)(10)`，`-il`/`-vm` 输出 `compose=30,20`；`-f` 在调用处抛
    `[TYPE_ERROR] 类型不匹配: 期望 T，但得到 int。参数 'x' 类型不匹配`（anonymous at 3:12）。
  - **影响**：`Compiler/Functions/GenericFunctionTests.GenericFunctionComposition` 暂保留；Conformance 仅收录
    `pipe<T,U,V>(value, first, second)` 这一三模式一致的形态。
  - **待办**：检查解释器泛型特化对返回 lambda 形参类型绑定的固化时机，修复后把 compose 迁入 Conformance。
  - **处置（2026-12-13 批次 20）**：闭包创建时用 `FreezeGenericTypeArguments` 把当前帧的泛型实参映射固化到 `FuncLangValue`（替换形参/返回注解并携带 `TypeArgumentMapping`），不再依赖已恢复的外层帧。探针 `/tmp/b20compose.old8` 三模式 `compose=30`，多实例化/嵌套捕获探针一致；回归 `GenericLambdaComposeTests`（2 例）。

- [x] **`() -> void` 空 Lambda 仅解释器可执行，IL/VM 把 `void` 当作未声明名称**
  - **来源**：`changes/2026-12-08-测试职责收敛与去重方案/` 批次 3 去重探针 `/tmp/b3probes/lambdas.old8` 第 2 行。
  - **现象**：`doNothing <- () -> void` 在 `-f` 可绑定并调用（`emptyLambda=0`）；`-il` 编译报
    「变量 'void' 未声明」，`-vm` 运行报 `NAME_ERROR 名称 'void' 未定义`。
  - **影响**：MODE_SUPPORT 未登记该差异，Conformance 不把解释器输出录为唯一快照；
    解释器回归暂保留在 `Backends/Interpreter/Functions/EmptyLambdaRegressionTests.cs`。
  - **待办**：裁决 `void` 是否可作为 lambda 表达式体（或把空 lambda 推荐写法 `() -> 0` 写入文档），
    三端统一后迁入 Conformance 并删除该回归文件。
  - **处置（2026-12-13 批次 24）**：裁决 `void` 可作 lambda/函数体表达式。解析期 `RewriteBareVoidBody` 把裸 `void` 改写为 `VoidLangValue` 字面量，IL 的 void 返回在 `leave`/`ret` 前清栈。三模式空 lambda 均可绑定并调用；旧解释器专用回归文件已删除，改由跨模式 `VoidLiteralAndLiteralReceiverCrossModeTests` 覆盖（跨模式用例按测试指南放 Backends，Conformance 仅收文件契约）。

- [x] **int64 字面量显示在三模式不一致**
  - **来源**：`changes/2026-12-08-测试职责收敛与去重方案/` 批次 4 去重探针 `/tmp/b4probes/shared1.old8`。
  - **现象**：`big <- 9223372036854775807` 后打印，`-f`/`-il` 为 `9.223372036854776E+18`，
    `-vm` 为 `9223372036854775808`。
  - **影响**：超出 int32 的整数字面量未进入 Conformance；原 Compiler/EdgeCases 的 int64 边界断言暂不迁移。
  - **待办**：统一整数字面量的解析/显示（long 还是 double），并在 MODE_SUPPORT 登记后补契约。
  - **处置（2026-12-13 批次 20）**：裁决为「Double 承载 + InvariantCulture 最短往返显示」，不引入 Int64 运行时值。删除 VM 的 `F0` 启发式（`VMValueFormatter` 与 VM `ToString` 转换），三模式均输出 `9.223372036854776E+18`、`1E-09`；`TypeOf` 提升结果 VM 为 `Int64`、解释器为 `Double` 作已知差异登记。回归 `VMBatch20NumericBoundaryTests`（8 例），MODE_SUPPORT 已同步。

- [x] **int 下溢 `-2147483648 - 1` 的 VM 结果与文档不符**
  - **来源**：批次 4 探针 `/tmp/b4probes/p4_int_min.old8`。
  - **现象**：`m <- -2147483648; m - 1` 在 `-f` 得 `-2147483649`（Double），`-il`/`-vm` 得 `2147483647`（Int）。
  - **影响**：MODE_SUPPORT 跨模式核对表只声明 IL 回绕、解释器/VM 提升为 double；
    VM 在下溢路径未提升，Conformance 不收录该形态。
  - **待办**：核对 VM 整数加法的提升条件（溢出 vs 下溢），修正后补三模式用例并同步 MODE_SUPPORT。
  - **处置（2026-12-13 批次 20）**：VM `Sub` 在 32 位上溢/下溢时提升为 Long，与 `Add`/`Mul` 同口径；`-2147483648 - 1` 三模式为 `-2147483649`（VM 为 `Int64`，解释器为 `Double`），IL 保持文档化 32 位回绕 `2147483647`。回归 `VMBatch20NumericBoundaryTests`，MODE_SUPPORT 已同步。

- [x] **IL 对字符串/混合集合做错误算术时返回垃圾整数而非报错**
  - **来源**：批次 4 探针 `/tmp/b4probes/terr3.old8`。
  - **现象**：`"hello" - 1`、`"hello" / 2`、`[1] + {2}` 在 `-f`/`-vm` 均抛语言错误（try/catch 可捕获），
    `-il` 编译运行后分别得到 `836966191`、`-1729000552`、`1675223240`。
  - **影响**：MODE_SUPPORT 明文「数组 + 列表混合一致报错」，IL 现状与文档冲突；
    原 Interpreter/EdgeCases/TypeErrorsTests 属解释器错误契约，保留在 Diagnostics，不迁 Conformance。
  - **待办**：修复 IL 数值二元运算的字符串/混合集合分派，补齐错误码后恢复三模式契约。
  - **处置（2026-12-12 批次 13）**：IL 加减乘除、取模、幂对「非原生数值静态类型」改走 `IlDynamicArithmetic` 语言层分派，不再直接发 CLR 算术指令。`"hello"-1`、`"hello"/2`、`[1]+{2}` 三模式均 `INVALID_OPERATION_ERROR`。回归 `IlBatch13OperatorSafetyTests`，见 batch13.md §3。

- [x] **IL 布尔参与算术/比较时发生隐式强转**
  - **来源**：批次 4 探针 `/tmp/b4probes/p14_coercions.old8`、`/tmp/b4probes/pbool.old8`。
  - **现象**：`true + 1` 在 `-il` 得 `2`，`"hello" < 5` 得 `false`，`true < "hello"` 在编译期报
    `INVALID_OPERATION_ERROR`；`-f`/`-vm` 均在运行期抛语言错误。
  - **影响**：MODE_SUPPORT 未登记布尔运算数差异；Conformance 不把 IL 输出录为快照。
  - **待办**：裁决布尔是否允许数值化，统一编译期/运行期与错误码后更新 MODE_SUPPORT。
  - **处置（2026-12-12 批次 13）**：裁决布尔不参与数值化。IL 加法对 bool 走语言层分派；大小比较对静态类型不匹配（含字符串 vs 数值）走 `IlDynamicComparison`。`true+1`、`"hello"<5`、`"hello">=5` 三模式均 `INVALID_OPERATION_ERROR`；`true < "hello"` 保持既有编译期拒绝。回归 `IlBatch13OperatorSafetyTests`，见 batch13.md §3–§4。

- [x] **VM 不支持字符串重复（`"abc" * 3`）**
  - **来源**：批次 4 探针 `/tmp/b4probes/pstrmul.old8`。
  - **现象**：`-f`/`-il` 输出 `abcabcabc`；`-vm` 报 `INVALID_OPERATION_ERROR 无法对类型 String 和 Int 执行乘法`。
  - **影响**：原 Compiler/EdgeCases/TypeErrorsTests 的字符串重复断言不迁 Conformance。
  - **待办**：确认字符串重复是否为语言特性，补齐 VM 后登记 MODE_SUPPORT。
  - **处置（2026-12-12 批次 13）**：裁决字符串重复为语言特性，与解释器同口径（次数 ≤0 或空串返回空串；字符串×整数与整数×字符串均支持）。VM `MulSlow` 补字符串分支，`"abc"*3`/`*0`/`*-1` 三模式均为 `abcabcabc`/空串/空串。回归 `VmBatch13TupleAndStringTests`，见 batch13.md §6；MODE_SUPPORT 已登记。

- [x] **VM `len(42)` 返回 0，解释器/IL 报错**
  - **来源**：批次 4 探针 `/tmp/b4probes/plen42.old8`。
  - **现象**：`len(42)` 在 `-f` 报 `INVALID_OPERATION_ERROR 42 不是列表类型`，
    `-il` 编译期报 `类型 Int32 没有 Length 或 Count 属性`，`-vm` 输出 `0`。
  - **影响**：Conformance 的空容器长度用例只覆盖集合/字符串，不覆盖非法实参。
  - **处置（2026-12-12）**：VM 原生 `len` 对非集合/非字符串实参改抛 `INVALID_OPERATION_ERROR 42 不是列表类型`（与解释器同错误码与文案），不再静默返回 0。回归 `CrossModeValueSemanticsTests.LenOnNonCollection_ErrorsInVmLikeInterpreter`。见治理方案 test.md §8.15。
  - **剩余**：IL 仍在编译期拒绝（阶段差异），错误时点统一不在本批范围。

- [x] **IL 注解局部变量重赋值不校验类型**
  - **来源**：批次 4 探针 `/tmp/b4probes/pannot.old8`。
  - **现象**：`x : int <- 42; x <- "hello"` 在 `-il` 编译运行成功并打印 `hello`；
    `-f` 报 `TYPE_ERROR 期望 int`，`-vm` 报「变量 'x' 类型不匹配: 期望 int」。
  - **影响**：MODE_SUPPORT 的「类型错误运行期化」未覆盖注解局部重赋值；该行为不迁 Conformance。
  - **待办**：在 IL 变量赋值路径补注解类型检查（或登记为既定差异），再决定契约归属。
  - **处置（2026-12-12 批次 13）**：与顶层全局同批修复，IL 对局部/形参/捕获绑定的无注解重赋值按声明注解校验；`del` 运行期清除后放行。`x:int<-42; x<-"hello"`、`letter:char<-'a'; letter<-"zz"` 三模式均 `TYPE_ERROR`；`int<-43`、`double<-2`、`object<-"text"` 保持可用。回归 `IlBatch13OperatorSafetyTests`，见 batch13.md §2。

- [x] **VM 的 `double as int` 四舍五入，解释器/IL 截断**
  - **来源**：`changes/2026-12-08-测试职责收敛与去重方案/` 批次 5 去重探针 `/tmp/b5probe/cast.old8`。
  - **现象**：`42.7 as int`、`3.7 as int` 在 `-f`/`-il` 得 `42,3`，`-vm` 得 `43,4`。
  - **影响**：Conformance `SYN-MOD-006-D1` 以 VM 覆写记录该差异，不把四舍五入录为唯一快照。
  - **处置（2026-12-12）**：VM 的 `Cast` 对 double→int 改为向零截断；`7.9 as int` 三模式均为 `7`。回归 `CrossModeValueSemanticsTests.NumericOperatorContracts_MatchAcrossAllThreeModes`。Conformance 的 VM 覆写待该套件复跑后移除。见治理方案 test.md §8.15。

- [x] **IL 对联合类型形参调用 `GetType()` 生成非法 IL**
  - **来源**：批次 5 探针 `/tmp/b5probe/union2.old8` 第 23 行 `value.GetType().Name`。
  - **现象**：`-il` 运行期报 `RUNTIME_ERROR Bad IL format`；`-f`/`-vm` 可调用，但返回的 `GetType().Name`
    分别为 `IntLangValue`/`StringLangValue`/`BoolLangValue` 与 `Int32`/`String`/`Boolean`。
  - **影响**：Conformance `SYN-MOD-005-N2` 只覆盖联合类型的集合元素与 `is` 守卫，不覆盖 `GetType()`。
  - **待办**：修复 IL 对联合注解形参的 `GetType()` 调用发射，并统一 `GetType().Name` 的三模式返回值。
  - **处置（2026-12-13 批次 40）**：非法 IL 已修复（object 接收者不再按静态 `System.Type` 发抽象方法调用）；名称统一改为语言语义：`ValueTypeGetTypeMethod` 让语言层 `GetType()` 返回与 `TypeOf` 等价的类型值，`TypeLangValue.Name` 给出 `Int`/`String`/`Bool`/类名等语言名。联合形参、`TypeOf(v).Name`、集合、用户类实例三模式逐行一致；用户类显式声明 `GetType()` 仍优先。回归 `GetTypeNameCrossModeTests` 4 例，见 batch40.md §2、test.md §8.75。

- [x] **IL 的 `switch` 不匹配枚举标签分支**
  - **来源**：批次 5 探针 `/tmp/b5probe/enum2.old8`（`case Neg.Cold` / `case Neg.Cool`）。
  - **现象**：`switch e { case Neg.Cold ... }` 在 `-f`/`-vm` 落到 `cold`，`-il` 落到 `default` 输出 `other`；
    改成 `switch e as int` + `case Neg.Cold as int` 后三模式一致（Conformance `SYN-OOP-007-N3` 采用该形态）。
  - **影响**：Conformance 不收录枚举标签形式的 `switch` 分支。
  - **待办**：核对 IL 对枚举标签 case 的常量比较生成，修复后补三模式用例。
  - **处置（2026-12-13 批次 17）**：类型推断对枚举成员访问返回 CLR 枚举类型，switch 标签按成员值生成常量比较；枚举标签形式三模式命中。见 test.md §8.40。

- [x] **`throw null` 的 catch 绑定值三模式不一致**
  - **来源**：批次 6 探针 `/tmp/b6probe/nullnamed.old8`。
  - **现象**：`throw null` 后 `catch (e)` 中 `e == null` 在 `-f` 为 `false`（包装成 `ErrorLangValue`），`-il`/`-vm` 为 `true`。
  - **影响**：`throw null` 不进入 Conformance；解释器形态保留在 `InterpreterExceptionBindingTests`，IL 形态保留在 `ThrownValueFidelityTests`。
  - **待办**：统一 null 抛出的绑定语义（建议保持原值 null），再补三模式契约。
  - **处置（2026-12-13 批次 17）**：解释器不再包装非错误值，`throw null` 绑定 `null`，三模式 `e == null` 为 true。见 test.md §8.40。

- [x] **裸 `catch` 的隐式 `exception` 仅解释器支持**
  - **来源**：批次 6 探针 `/tmp/b6probe/bare.old8`。
  - **现象**：`catch { ... exception ... }` 在 `-f` 正常；`-il` 编译错误「变量 'exception' 未声明」；`-vm` 运行期 `NAME_ERROR`。
  - **影响**：无参 catch 用例不迁 Conformance；解释器隐式绑定保留在 `InterpreterExceptionBindingTests`。
  - **待办**：裁决无参 catch 是否提供隐式异常变量；若提供，三端统一名称与绑定。
  - **处置（2026-12-13 批次 17）**：无参 catch 提供隐式 `exception` 绑定，与命名 catch 同值；IL 按命名 catch 路径声明局部，VM 同步登记。三模式 `bare:x`。见 test.md §8.40。

- [x] **捕获后的集合值索引仅 IL/VM 可用**
  - **来源**：批次 6 探针 `/tmp/b6probe/nulllist.old8`。
  - **现象**：`throw [1,2,3]` 后 `e[0]`、`throw {"a":1}` 后 `e["a"]` 在 `-il`/`-vm` 取回元素；解释器 `e` 为 `ErrorLangValue`，索引抛 `INVALID_OPERATION_ERROR 不支持的集合类型`。三模式 `ToStr()` 均为原集合形态。
  - **影响**：Conformance 只断言捕获值的 `ToStr()`/整体输出，不索引；原值索引保留在 `ThrownValueFidelityTests`。
  - **待办**：统一解释器捕获值的结构访问（透传原值或提供索引），并对齐错误码。
  - **处置（2026-12-13 批次 17）**：解释器保留抛出原值，数组/字典的索引与 `ToStr()` 三模式一致（`arr-index:1`、`dict-key:1`）。见 test.md §8.40。

- [x] **`if` 分支内首次定义的变量在分支外可见性不一致**
  - **来源**：批次 6 探针 `/tmp/b6probe/branch.old8`。
  - **现象**：函数内 `if ... { x <- "s" } else { x <- 42 }` 之后读取 `x`：解释器对仅在 then 分支定义的名称报 `NAME_ERROR 名称 'x' 未定义`，`-il`/`-vm` 正常返回 `ok:s`。
  - **影响**：`ErrorPropagation_AssignmentError_PropagatesFromAssignment` 的解释器分支作用域语义保留在 `InterpreterExceptionBindingTests`，不迁 Conformance。
  - **待办**：裁决分支作用域变量的提升规则，三端统一。
  - **处置（2026-12-13 批次 20）**：与「分支作用域隔离的跨模式差异」同一裁决：分支体是块作用域，then/else 各自声明的名字在 if 之后都不可见（IL/VM 已对齐解释器）。回归 `CrossModeBlockScopeIsolationTests` 的 if/elif/else 用例。

- [x] **`typeof` 对运行时错误返回的类型名不一致**
  - **来源**：批次 6 探针 `/tmp/b6probe/typeof.old8`。
  - **现象**：`try { x <- 1 / 0 } catch (e) { typeof(e) }` 在 `-f`/`-vm` 为 `ZeroDivisionError`，`-il` 为 `ExceptionWrapper`。
  - **影响**：`NestedException_BubbleUp_OuterCatchesInner` 依赖 `typeof(e1) == "ZeroDivisionError"` 的解释器形态，保留在 `InterpreterExceptionBindingTests`。
  - **待办**：统一 `typeof` 对错误值的类型名映射（IL 不应泄漏 `ExceptionWrapper`）。
  - **处置（2026-12-13 批次 17）**：IL 的 `ExceptionWrapper` 对外呈现语言错误类型名，`typeof` 三模式 `ZeroDivisionError`。见 test.md §8.40。

- [x] **`spawn(对象方法)` 仅解释器可调用**
  - **来源**：批次 7 探针 `/tmp/b7probe/spawnmethod.old8`。
  - **现象**：`t <- spawn(c.work)` 在 `-f` 返回 7；`-il` 编译期 `INVALID_OPERATION_ERROR 类型 C 没有属性 work`；`-vm` 运行期 `ATTRIBUTE_ERROR 类型 'BytecodeObject' 没有属性 'work'`。
  - **影响**：对象方法线程入口不迁 Conformance；线程契约只覆盖函数/lambda 入口。
  - **待办**：裁决 `spawn` 是否支持绑定方法（含接收者捕获），三端统一或统一报错码。
  - **处置（2026-12-13 批次 17）**：IL 生成绑定方法入口，VM 在调用发射时把 `spawn(c.work)` 归一为 `Instance` 并创建绑定 lambda；三模式 `spawn:Thread(...)`。见 test.md §8.40。

- [x] **原生 `void` 值与 `null` 比较在 IL 编译失败**
  - **来源**：批次 7 探针 `/tmp/b7probe/voidnull.old8`。
  - **现象**：`func nothing() -> void {}` 后 `nothing() != null` 在 `-f` 得 `true`、`-vm` 正常，`-il` 编译期 `IL001 无效的IL代码: Common Language Runtime detected an invalid program`。
  - **影响**：该形态不迁 Conformance；IL 验证缺陷已由后端诊断用例覆盖。
  - **待办**：为 `void` 结果参与比较时生成合法 IL（或统一按 `null` 处理）。
  - **处置**：IL 调用点统一压入 `VoidLangValue.Instance`，void 函数裸 `return` 前补 `Pop`，推断侧把 void 调用映射为 `VoidLangValue`；三模式输出 `void=true`。回归 `E2ExecutionIntegrityRegressionsTests.T194_*`，见 test.md §8.7。

- [x] **IL 递归泛型特化把 `[DEBUG] Reusing existing specialization` 打到 stdout**
  - **来源**：批次 8 去重迁移的递归泛型用例（`GenericFunction_RecursiveImplicitCalls_WorksAcrossAllThreeModes`）。
  - **现象**：`-il` 执行递归泛型特化时输出 `[DEBUG] Reusing existing specialization`，污染与 `-f`/`-vm` 共享的 stdout 契约。
  - **影响**：该形态不迁共享 stdout 的 Conformance；IL 专有调试输出保留在 `CrossModeDefectsRetainedTests`。
  - **待办**：移除或改为仅在 `-d`/debug 日志级别输出。
  - **处置（2026-12-13 批次 18）**：`GenericMethodSpecializer` 中的调试 `PrintLine` 已删除；`/tmp/b18/comparable2.old8` 三模式输出 `1 / -1 / -1`，无 DEBUG 行。见 test.md §8.41。

- [x] **用户类 `dispose()` 在 IL 模式从不执行**
  - **来源**：批次 9 去重探针（`UsingStatement_DisposeModifiesFields_FieldsUpdatedCorrectly`）。
  - **现象**：`using handle <- FileHandle(...)` 结束后 `handle.isOpen` 在 `-f`/`-vm` 为 `false`，`-il` 仍为 `true`（从未调用用户类 `dispose`）。
  - **影响**：该形态保留在 `UsingStatementRetainedTests`，不迁 Conformance。
  - **待办**：让 IL 的 using 释放流程调用用户类 `dispose`，三端统一。
  - **处置（2026-12-13 批次 18）**：IL using 释放经 `UsingStatementRuntimeExtensions`/`LifecycleRuntime` 调用用户 `dispose`/`Dispose` 一次；探针 `/tmp/b18/dispose_using.old8` 三模式块后 `open=false`，`using_defer` 只调用一次。见 test.md §8.41。

- [x] **循环内 `defer` 在 IL 丢失，VM 按迭代执行**
  - **来源**：批次 9 去重探针（`DeferStatement_InLoop_RegistersMultipleTimes`）。
  - **现象**：`for i <- 0, i < 3, i++ { defer count <- count + 1 }` 在 `-f` 结束得 `3`；`-il` 不执行循环内 defer（对循环变量的 defer 表达式还会编译报错）；`-vm` 每次迭代结束执行。
  - **影响**：解释器形态保留在 `DeferStatementRetainedTests`，VM 形态保留在 `VMDeferStatementRetainedTests`。
  - **待办**：统一循环内 defer 的注册与执行时机。
  - **处置（2026-12-13 批次 18）**：契约定为函数级 LIFO、循环每轮各注册一次、函数退出时执行；IL 每轮注册且循环变量按轮捕获，VM 改为 `DeferClosure` 闭包动作在函数退出时排空（原「每次迭代结束执行」为偏离契约）。`defer_loop2` 三模式 count=3，`defer_loop_var` 三模式 `Defer 3/2/1`。见 test.md §8.41。

- [x] **`defer` 与外层 `catch` 的执行先后在 VM 相反**
  - **来源**：批次 9 去重探针（`UsingWithDeferAndException_BothExecute`）。
  - **现象**：异常从 `using` 块抛出后，VM 先执行 defer 再进入外层 `catch`；`-f`/`-il` 先进入 `catch`，函数返回前才执行 defer。
  - **影响**：VM 顺序保留在 `VMUsingRetainedTests`，不迁 Conformance。
  - **待办**：裁决 defer 与异常传播的先后顺序，三端统一。
  - **处置（2026-12-13 批次 18 复测）**：探针 `/tmp/b18/defer_order.old8`（using 块抛错 + defer + 外层 catch）三模式均为 `dispose / boom / defer / catch / after`，顺序一致，无需代码改动。

- [x] **`defer` 内 `throw` 的三模式行为不一**
  - **来源**：批次 9 去重探针（`DeferStatement_ExceptionInDefer_ExecutesCorrectly`）。
  - **现象**：defer 块中抛错时 `-f` 把错误写到 stderr 后吞掉、`-il` 静默、`-vm` 可被外层 `catch` 捕获（并继续执行其余 defer）。
  - **影响**：仅 VM 形态保留在 `VMDeferStatementRetainedTests`。
  - **待办**：统一 defer 中异常的传播语义与错误输出。
  - **处置（2026-12-13 批次 18）**：按语法文档统一为「stderr 打印 `Defer执行异常: …`、继续执行剩余 defer、不向调用方传播」；VM `ExecuteDefers` 单动作异常隔离并改用 `LifecycleRuntime.ReportDeferFailure`。探针 `/tmp/b18/defer_throw.old8` 三模式均打印 `Defer执行异常: Defer error`、继续 `Defer 1`/`After`、外层 catch 不触发。见 test.md §8.41。

- [x] **`try/catch` 中的 `break`/`continue` 在 IL 丢失循环变量更新**
  - **来源**：批次 9 去重探针（`BreakContinue_WithErrorHandling_HandlesBreakInTryCatch`）。
  - **现象**：循环体内 `try { if ... { break } if ... { continue } ... } catch { }` 的计数值，`-f` 得 `count: 5, sum: 18`，`-il` 结果不一致（break/continue 跳出时丢失计数更新）。
  - **影响**：解释器形态保留在 `JumpStatementRetainedTests`。
  - **待办**：修复 IL 对 try/catch 内 break/continue 的局部变量写回。
  - **处置（2026-12-13 批次 18 复测）**：探针 `/tmp/b18/break_try.old8` 复刻保留用例，三模式均 `count: 5, sum: 18`，IL 已不再丢失计数更新，无需代码改动。

- [x] **`switch` 的 `case [1~3]` 在 VM 不匹配**
  - **来源**：批次 9 去重探针（`Switch_WithRangeLiteral_MatchesAnIncludedValue`）。
  - **现象**：`switch 2 { case [1~3] { result <- 1 } default { result <- 2 } }` 在 `-f`/`-il` 得 `1`，`-vm` 落到 `default` 得 `2`。
  - **影响**：IL 形态保留在 `SwitchRangeRetainedTests`，不迁 Conformance。
  - **待办**：修复 VM 对 switch 范围字面量 case 的匹配。
  - **处置（2026-12-12 批次 10）**：`VisitSwitchStatement` 对 `RangeLiteralExpression` 的 case 改发 `In`（在范围数组里按值查找），不再拿 switch 值与整个数组做相等比较。探针 `true`/`"hi"`/`2`/`3.5`/`3` 三模式均为 `out out in out in`。回归 `VMCollectionAndPatternRegressionTests.SwitchRangeCase_MatchesIncludedValueAndRejectsOthers`，见 test.md §8.32。

- [x] **IL 拒绝动态端点的 `for-in` 范围**
  - **来源**：批次 9 去重探针。
  - **现象**：端点为变量/表达式的范围（如 `[a~b]`）在 `-f`/`-vm` 可迭代，`-il` 编译期拒绝。
  - **影响**：Conformance 只收录字面量端点范围。
  - **待办**：让 IL 支持动态端点范围，或统一报错并登记 MODE_SUPPORT。
  - **处置（2026-12-13 批次 17 复测）**：探针 `/tmp/b17/il2_dynrange.old8`（`for i in [a~b]`，端点来自变量）三模式均 `sum=10`，IL 已可编译执行；本项无需代码改动。

- [x] **for-in 解构在 IL 不可用**
  - **来源**：批次 9 去重探针（`VMForInDestructuringTests` 的跨模式对照）。
  - **现象**：`for (a, b) in pairs` 解构迭代在 `-f`/`-vm` 可用，`-il` 不支持。
  - **影响**：解构契约只保留在 `VMForInDestructuringTests`（解释器/VM 对照），不迁 Conformance。
  - **待办**：补齐 IL 的 for-in 解构生成。
  - **处置（2026-12-13 批次 17）**：`ForInElementConverter` 为 IL 生成逐元素解构赋值；`for a, b in pairs` 三模式 `total=14`（`il1_destructure`）。见 test.md §8.40。

- [x] **枚举 `as string` 在 IL/VM 返回数值字符串**
  - **来源**：批次 9 去重探针（`EnumMetadata_AsStringAndRuntimeProperties_ExposeEnumAndMemberNames`）。
  - **现象**：`c <- Color.Green; c as string` 在 `-f` 得成员名 `Green`，`-il`/`-vm` 得数值字符串（`20`）。
  - **影响**：名称转换形态保留在 `EnumRetainedTests`，不迁 Conformance。
  - **待办**：统一枚举 `as string` 语义（建议成员名）并登记 MODE_SUPPORT。
  - **处置（2026-12-13 批次 17）**：`as string` 取成员名，`ToStr()` 仍为数值；三模式 `name=Green num=20`。见 test.md §8.40。

- [x] **枚举成员常量表达式仅解释器接受**
  - **来源**：批次 9 去重探针（`EnumFlags_PowerOfTwoValuesAndCombinations_WorkCorrectly`）。
  - **现象**：`enum Permission { ReadWrite <- 1 + 2, All <- 1 + 2 + 4 }` 的常量表达式成员值在 `-f` 正常求值，`-il`/`-vm` 行为不一致。
  - **影响**：标志位组合形态保留在 `EnumRetainedTests`。
  - **待办**：统一枚举成员常量表达式的求值或统一报错。
  - **处置（2026-12-13 批次 17）**：新增 `EnumMemberValueEvaluator`，IL/VM 解析期求值常量表达式；三模式 `rw=3,all=7`。见 test.md §8.40。

- [x] **跨枚举类型的相等/排序在 IL 不报错**
  - **来源**：批次 9 去重探针（`EnumComparison_DifferentEnumTypes_EqualIsFalseAndOrderingThrows`）。
  - **现象**：不同枚举类型值 `==` 在 `-f` 为 `false`、`-il` 结果不一致；`<` 在 `-f` 抛 `InvalidOperationError`，IL 不按同一语义拒绝。
  - **影响**：跨枚举比较形态保留在 `EnumRetainedTests`。
  - **待办**：统一跨枚举相等/排序的类型检查与错误码。
  - **处置（2026-12-13 批次 17）**：`ComparisonOpHelper` 识别不同枚举，`==`/`!=` 返回 false/true，排序运算符 `INVALID_OPERATION_ERROR`；同一枚举与整数按数值比较。IL 在编译期拒绝。见 test.md §8.40。

- [x] **访问缺失枚举成员的错误码三模式不一致**
  - **来源**：批次 9 去重探针（`EnumAccess_NonExistentMember_ThrowsNameError`）。
  - **现象**：`Color.Yellow` 在 `-f` 抛 `NameError`，`-il`/`-vm` 的错误类型或错误码不同。
  - **影响**：该负例保留为解释器形态（`EnumRetainedTests`），不迁 Conformance 错误用例。
  - **待办**：统一缺失枚举成员的错误码。
  - **处置（2026-12-13 批次 17）**：三模式 `NAME_ERROR`，消息「名称 'Color.Yellow' 未定义」；IL 编译期，其余运行期（`en2_missing`）。见 test.md §8.40。

- [x] **`where T: comparable` 约束只在 IL 特化，VM 拒绝**
  - **来源**：批次 10 去重（`Compiler/Types/GenericTypeInferenceTests` 保留片段）。
  - **现象**：同一泛型函数带 `comparable` 约束，`-il` 可特化执行，`-vm` 报错拒绝；解释器行为需再对齐。
  - **影响**：该约束形态留在编译器推断套件，不迁 Conformance。
  - **待办**：统一三模式对 `comparable` 约束的接受与检查。
  - **处置（2026-12-13 批次 18 复测）**：探针 `/tmp/b18/comparable2.old8`（`int`/`string` 隐式特化）三模式均 `1 / -1 / -1`，VM 已不拒绝；IL 另有 `[DEBUG]` 输出待本批统一。

- [x] **用户类 `Dispose` 的调用时机三模式不一致**
  - **来源**：批次 10 去重（`VM/ErrorHandling/VMResourceCleanupTests` 保留）。
  - **现象**：自定义类在 `using`/`defer` 下，`-vm` 调用用户 `Dispose` 且 `using+defer` 会双重调用；`-f`/`-il` 不调用。
  - **影响**：资源清理语义保留为 VM 机制文件。
  - **待办**：确定并统一用户 `Dispose` 的调用契约。
  - **处置（2026-12-13 批次 18）**：契约定为块/函数退出时调用用户 `dispose`/`Dispose` 恰好一次（`LifecycleRuntime` 统一路由）；VM 双重调用根因是旧 inline defer 路径在 using try 区内触发 finally，改为闭包动作后消除。`dispose_using`/`using_defer` 三模式验证。见 test.md §8.41。

- [x] **interface/基类泛型约束三模式行为不一致**
  - **来源**：批次 10 去重（`VM/Generics/VMGenericConstraintsTests`、`VMGenericConstraintExtensionTests` 保留）。
  - **现象**：interface & 基类约束在解释器可接受、IL 编译拒绝、VM 可能给出错误结果；`new()` 约束存在 VM-only 接受形态。
  - **影响**：约束矩阵保留在 VM 机制文件，不迁 Conformance。
  - **待办**：统一约束检查并登记 MODE_SUPPORT。
  - **处置（2026-12-13 批次 18）**：`GenericConstraintValidator` 新增 `IsLanguageTypeAssignable`/`InterfaceReaches`，`class Has implements IHas` 与 `class Child extends Base` 三模式接受；`new()` 约束形态仍留待后续批次。探针 `/tmp/b18/iface_constraint.old8`、`base_constraint.old8`。见 test.md §8.41。

- [x] **静态链式调用与静态 List 字段在解释器/IL 失败**
  - **来源**：批次 10 去重（`VM/Types/VMStaticMemberTests` 保留）。
  - **现象**：静态方法链式调用与静态 List 字段在 `-vm` 正常，解释器报 `NAME_ERROR`，IL 抛 `NotSupportedException`。
  - **影响**：该形态留在 `VMStaticMemberRetainedTests`。
  - **待办**：补齐解释器/IL 的静态成员链式访问与静态集合字段。
  - **处置（2026-12-13 批次 33）**：IL 在 `TryEmitUserStaticMethodCall` 遇到尚未 `CreateType` 的 `TypeBuilder` 时不再反射枚举方法，改由 `GenerateRegularInstanceMethodCall` 的预登记 `MethodBuilder` 路径发射静态调用；解释器 `TypeTemplate.CallStaticMethod` 改为在调用者作用域预先求值实参、再以临时绑定注入隔离的执行管理器（静态方法体仍不可见调用者局部变量）。`Calculator.square(Calculator.add(3,2))` 输出 25、静态 List 字段注册 3 项在 `-f`/`-il`/`-vm` 一致；回归 `StaticMemberChainedCrossModeTests` 4/4，`VMStaticMemberRetainedTests` 保留未改动。探针 `/tmp/b33/`。见 test.md §8.68。

- [x] **条件导入与动态导入仅解释器支持**
  - **来源**：批次 11 模块域去重（`Interpreter/Modules/AdvancedImport` 保留）。
  - **现象**：`if/switch` 门控的 import 与运行时路径的 dynamic import 在 `-f` 可用，`-il`/`-vm` 不按条件/动态语义处理。
  - **影响**：两种导入形态保留在解释器机制文件，不迁 Conformance。
  - **待办**：明确两模式的导入语义并登记 MODE_SUPPORT，或统一拒绝。
  - **处置（2026-12-13 批次 22）**：条件导入补齐 IL 块级别名登记（`VisitImportStatement` 内 `local.ModuleAliases` 补登记）后三模式按分支生效；`dynamic import` 仍仅解释器支持，已在 MODE_SUPPORT 登记为已知限制。探针 `/tmp/b22cond`（`[DEBUG] hi` 三模式）、`/tmp/b22cond2`（`Production mode`）、`/tmp/b22dyn`；回归 `ModuleImportCrossModeBatch22Tests` 3/3。见 test.md §8.50。

- [x] **VM 的 `lazy import ... as` 别名缺失**
  - **来源**：批次 11 模块域去重（`LazyImportSyntaxTest` 保留片段）。
  - **现象**：`lazy import` 别名形式解释器与解析器接受，VM 未实现别名绑定。
  - **影响**：别名 lazy 形态保留在解释器侧。
  - **待办**：补齐 VM 的 lazy 别名导入。
  - **处置（2026-12-13 批次 22）**：`import "mod" as m` 现在统一发 `GetModuleSymbol(ModuleObjectSymbol)` + `StoreGlobal`，`LoadedModule` 对无显式模块对象的文件模块返回 `VmModuleValue` 符号视图，`GetField`/`CallMethod` 按导出符号解析。lazy 与非 lazy 别名三模式输出一致（42/42）。探针 `/tmp/b22lazy`，回归 `ModuleImportCrossModeBatch22Tests` 3/3。见 test.md §8.50。

- [x] **IL 对循环导入栈溢出**
  - **来源**：批次 11 模块域去重（`Interpreter/Modules/ErrorHandling/Circular*` 保留）。
  - **现象**：循环导入在解释器给出循环依赖检测/恢复语义，IL 直接栈溢出。
  - **待办**：IL 增加循环导入检测并统一错误码。
  - **处置（2026-12-12）**：IL 在编译期用 `LocalManager.ModuleImportStack` 检测重复展开并抛 `ImportError`（不再沿 `ModuleCache` 递归）；VM 的子模块虚拟机继承父注册表的「加载中」集合，同样输出 IMPORT_ERROR；`-vm` 修复前也会栈溢出（退出 134），一并覆盖。三模式现均退出 1 并给出循环依赖诊断。证据见 `changes/2026-12-12-Todo分阶段治理方案/test.md` §8.5，回归 `CircularImportRetainedTests` 3/3。

- [x] **模块命名空间隔离与提升顺序三模式不一致**
  - **来源**：批次 11 模块域去重（`Interpreter/Modules/Namespace/ModuleNamespace*` 保留）。
  - **现象**：同名符号提升顺序在解释器/其它模式呈 first-wins 与 later-wins 差异，选择性别名导入在 IL/VM 报 `NAME_ERROR`。
  - **待办**：统一命名空间隔离与导入提升规则，登记 MODE_SUPPORT。
  - **处置（2026-12-13 批次 29，部分）**：契约定为「后导入覆盖先导入」。IL 模块内联期间允许覆盖已登记符号（`RegisterFunctionBinding/RegisterFunctionParameters`），与解释器/VM 一致；新增 `LocalManager.FileModuleExports` 在内联前后做符号表差异快照，缓存命中与 `import { x as y }` 按该模块自身导出解析别名。探针 `/tmp/b29/mod/m1.old8` 三模式 `from B`，`m2.old8` 三模式 `from A`/`from B`；回归 `SelectiveImportOrderCrossModeTests`。
  - **处置（2026-12-13 批次 47，m4）**：IL 命名空间别名成员访问改为按该别名的导出快照（`ModuleAliasExports`）解析，两个模块的同名函数不再串味；回归 `ModuleAliasSameNameFunctionCrossModeTests` 3 例（同签名、不同参数类型、与普通导入混用），三模式输出一致。
  - **处置（2026-12-13 批次 48，m3 原形收口）**：原 m3 形状（同模块内函数读写模块级变量）在当前 HEAD 的普通/选择性/别名三种导入形式下 `-f`/`-il`/`-vm` 均输出 `42`，批次 44 的模块变量存储共享已覆盖。
  - **仍待办（批次 48 工具复检发现）**：嵌套导入链上，被导入模块的函数读取再下一层导入模块的变量（`base`）时，`-il` 报「变量 'base' 未声明」，`-f`/`-vm` 正常（普通/选择性/别名三种入口同形）。见下方「批次 48 探针顺带发现」。
  - **处置（2026-12-13 批次 49，M1）**：IL 内联导入时记录 `GlobalVariableScope.ActiveModuleImports`，被内联模块的模块变量槽位进入 `FileModuleExports.VariableSlots`，模块函数内访问下层模块变量与 `alias.member` 都按提供方槽位读取；探针 `/tmp/b48p/m3n/` 的普通/嵌套两级/别名/选择性四种入口三模式均 `42`/`41`。回归 `NestedModuleVariableCrossModeTests` 7 例。该条目收口；同批复检发现的入口函数内读导入变量、VM 导入写回、相对导入基准目录三项差异已另立待办。

- [x] **VM 字典转导入类实例的默认字段丢失**
  - **来源**：批次 11 模块域去重（`VM/Modules/VMImportTests` 保留）。
  - **现象**：字节码层把字典转成导入类实例时，VM 的默认字段与解释器/IL 不一致。
  - **待办**：对齐 VM 字典到类实例的字段初始化。
  - **处置（2026-12-13 批次 28）**：字段默认值此前一律从入口文件的常量池按索引取值，父类定义在其它模块时索引落在错误常量池。现按「类层级 + 所属字节码文件」逐层解析（`GetClassHierarchyWithFiles`），每层从自己模块的常量池取默认值；实例布局、字段写入类型校验与字典转换共用该层级。回归 `ImportedClassDefaultsCrossModeTests` 2 例（继承默认字段保留、字典覆盖继承字段），三模式 `Bob/5/1`、`Bob/9/1`。

- [x] **字符串扩展方法的 `ToUpper()` 在 f/il 不生效**
  - **来源**：批次 12 类域去重探针（`SYN-FN-006-N3` 删除改用例）。
  - **现象**：`extension string { func shout() -> string { return this.ToUpper() + "!" } }` 在 `-f`/`-il` 输出 `hi!`，`-vm` 输出 `HI!`。
  - **影响**：扩展方法公共契约退回到保留套件；该用例不迁 Conformance。
  - **待办**：统一扩展方法接收者上字符串方法的调用语义。
  - **处置（2026-12-13 批次 20 复测）**：探针 `/tmp/b21extupper.old8` 三模式均输出 `HI!`，缺陷已被前批的扩展方法接收者修复收口，无需代码改动；可随扩展契约迁移 Conformance。

- [x] **带约束的泛型扩展在 f/il 无法执行**
  - **来源**：批次 12 类域去重探针（`SYN-FN-006-E1` 删除改用例）。
  - **现象**：`extension list<T: struct>` 的实例方法在 `-f` 报 `INVALID_OPERATION_ERROR`（BytecodeExtensionMethod 不支持解释模式）、IL 反射构造失败；仅 VM 给出正确的 `TYPE_ERROR` 约束诊断。
  - **影响**：该负例保留在解释器/VM 扩展套件，不迁 Conformance。
  - **处置（2026-12-13 批次 21）**：根因是 VM 把 `BytecodeExtensionMethod`（只支持 `ExecuteInVM`，`Execute`/`GenerateIl` 抛 `NotSupportedException`）写进进程级 `InstanceMethodRegistry`，同进程后续解释器/IL 命中该包装器。`VirtualMachine.RegisterExtensionMethods` 改为只登记 VM 私有表；约束满足/违反三模式结果一致。探针 `/tmp/b21genext.old8` 三模式 `6`；`GenericExtensionConstraintCrossModeTests` 5 例通过（含 VM 先行后解释器/IL 的污染顺序）。

- [x] **多级 `super.method()` 链三模式结果不同**
  - **来源**：批次 12 类域去重（继承保留片段）。
  - **现象**：父方法读取子类重声明字段时，`-f` 与 `-il` 输出不同，`-vm` 报方法不存在。
  - **待办**：统一 `super` 调用与字段解析语义。
  - **处置（2026-12-13 批次 28）**：同名实例字段改为「名字共享一份存储」——IL 子类重声明可访问的同类型字段时复用父类 `FieldInfo` 槽位（`ClassInitRuntimeExtensions.DefineFields`），父类方法读到最派生类写入的值；VM 类方法体内裸方法调用按隐式 `this.method()` 发 `LoadThis + CallMethod`，运行期按实际类型分派。探针 `/tmp/b28/field.old8` 三模式均 `3`；`/tmp/b28/super.old8` 的解释器/VM 均 `43`、`33`。回归 `InheritedFieldRedeclarationCrossModeTests` 3 例。IL 类方法体内**裸**实例方法调用仍报 `NAME_ERROR`（既有缺口，另立条目）。

- [x] **IL：类方法体内裸实例方法调用报 NAME_ERROR**
  - **来源**：2026-12-13 批次 28 收口 Todo 1581 时实测（`/tmp/b28/s1.old8`）。
  - **现象**：`class A { func value() -> int { return 1 } func describe() -> int { return value() } }` 在 `-f`/`-vm` 按隐式 `this.value()` 正常，`-il` 报 `NAME_ERROR 名称 'value' 未定义`；显式 `this.value()` 三模式一致。属 IL 既有缺口，非本批引入。
  - **待办**：IL 把类方法体内的裸调用按「局部绑定 → 本类/父类实例方法 → 全局函数」解析，复用 `this.method()` 的实例调用发射，补三模式回归。
  - **处置（2026-12-13 批次 30）**：IL 在 `VisitInstance` 未命中方法时新增隐式 this 兜底——`LocalManager.TryResolveBuildingMethod` 命中本类/父类方法便复用 `DotOperatorILHelper.GenerateInstanceMethodCall` 发射 `this.method()`；`TypeInferenceVisitor.VisitInstance` 同步解析返回类型，避免裸调用参与运算/返回时的栈类型错配。解释器在 `VisitInstance` 前置隐式 this 分派，并用「匿名 lambda 或捕获了外层环境的闭包」区分局部绑定与同名顶层函数（顶层具名函数不再抢先）。探针 `/tmp/b30/s1`（裸调用）、`s2`（同名顶层函数冲突，实例方法优先）、`s3`（显式 `this`）、`s4`（裸 `return value()`）、`s5`（局部 lambda 遮蔽）三模式全部一致，分别输出 `2/2/2/1/51`；回归 `ImplicitThisMethodCallCrossModeTests` 4 例 + `InheritedFieldRedeclarationCrossModeTests` 裸调用用例纳入 IL（共 7 例通过）。

- [x] **断言失败消息的引号格式三模式不一**
  - **来源**：2026-12-13 批次 28 Spawn/Assert 对齐时实测。
  - **现象**：`Assert(false, "x")` 三种模式均抛 `ASSERTION_ERROR`，但异常消息里期望值的呈现不同：解释器为带引号 `"x"`，IL/VM 为裸 `x`。错误码已一致，仅文案差异。
  - **待办**：统一断言失败消息的字符串呈现（带引号或统一裸值）。
  - **处置（2026-12-13 批次 29）**：统一按语言显示口径渲染——`AssertHelper` 的消息模板与 VM `DisplayAssertValue` 均走 `VMValueFormatter.FormatValueForDisplay`（字符串带引号、布尔小写）。探针 `Assert.Equal("x","y")` 三模式消息均为 `断言失败: 期望值 '"x"' 但实际为 '"y"'`；回归 `ValueConversionAndAssertMessageContractTests.AssertFailureMessage_QuotesStringsInAllModes`。

- [x] **IL：布尔值 `.ToInt()` 返回垃圾值**
  - **来源**：2026-12-13 批次 28 IL 泛型嵌套函数代理的邻近探针。
  - **现象**：`return (b == "hi").ToInt()` 在 `-il` 返回非 0/1 的垃圾值；与泛型无关、独立复现；`-f`/`-vm` 正常。
  - **待办**：核查 IL 对布尔接收者 `.ToInt()` 的返回值转换路径。
  - **处置（2026-12-13 批次 29）**：`ValueTypeToIntMethod` 原先按接收者静态类型直接返回 `IntLangValue`，调用方却按原生 `int` 读取。现改为与 `ToBool/ToDouble/ToChar` 同口径：`IlValueBridge.EmitLoadWrapped` 包装接收者，helper 返回原生 `int`，`GetReturnTypeInternal => typeof(int)`。探针 `(s == "hi").ToInt()/true.ToInt()/false.ToInt()/2.9.ToInt()` 三模式 `1/0/1/0/3`；回归 `ValueConversionAndAssertMessageContractTests.BoolAndNumericToInt_AllModes`。

- [x] **方法重载与嵌套类在 VM/IL 受限**
  - **来源**：批次 12 类域去重（类声明/实例化保留片段）。
  - **现象**：重载方法在 VM 运行期报 `虚拟机模式不支持非常量默认参数表达式: MethodOverloadList`；IL 无法调用 `Outer.Make()` 返回 `Inner` 的嵌套类构造。
  - **待办**：补齐 VM 重载分派与 IL 嵌套类返回类型的解析。
  - **处置（2026-12-13 批次 40）**：VM 把 `MethodOverloadList` 登记为方法，`SelectOverloadedMethod` 按元数 + 注解类型打分，内联缓存仅在唯一可接受重载时命中；IL 递归生成嵌套类型并登记短名别名，字段定义跳过 `TypeTemplate`。探针 `overload.old8` 三模式 `3/6/int/str`，`nested.old8`/`nested_instance.old8`/`nested_two_level.old8` 三模式 `7/7`、`5`、`21`。回归 `OverloadDispatchAndNestedClassCrossModeTests` 5 例，见 batch40.md §2、test.md §8.75。

- [x] **mixin 静态成员、MRO 与覆盖三模式不一致**
  - **来源**：批次 12 类域去重（mixin 保留片段）。
  - **现象**：mixin 静态成员在 `-f`/`-vm` 失败；`mixin C with A, B` 的 MRO 在 `-f` 取 `B`，`-il`/`-vm` 报错；类覆盖 mixin 方法在 VM 失败。
  - **待办**：统一 mixin 的静态成员、方法解析顺序与覆盖规则。
  - **处置（2026-12-13 批次 40）**：IL 的 `MergeMixinMembers` 按「自身 > `with` 靠后 > 靠前 > `extends` 父 mixin」合并；静态字段读写统一用 `ldsfld`/`stsfld`（根因是运算赋值路径 `EmitOperationSetValueToIl` 在静态方法里压 `ldarg.0` 导致 invalid program）。VM 按优先级登记 mixin，静态成员登记为同名外壳类，方法查找沿类继承链按优先级深度优先展开。探针 `mixin_static` 三模式 `1 2 2`、`mixin_mro` 三模式 `B`、`mixin_override` 三模式 `class`。回归 `MixinStaticAndMroCrossModeTests` 5 例，见 batch40.md §2、test.md §8.75。残留：实例方法内不写类名访问静态字段（裸名）解释器与 IL/VM 仍不一致，另记「批次 40 验证顺带发现」。

- [x] **接口 `is`/`as` 与接口类型参数三模式不一致**
  - **来源**：批次 12 类域去重（接口保留片段）。
  - **现象**：`m is Runnable` 在 `-f`/`-vm` 为 true、`-il` 为 false；`as` 在 `-il` 失败、在 `-vm` 对无关类返回非空；接口类型参数在 `-il` 失败；VM 缺接口默认方法。
  - **待办**：统一接口运行时检查与默认方法支持，登记 MODE_SUPPORT。
  - **处置（2026-12-13 批次 29，部分）**：IL 新增 `IlInterfaceRegistry`（类 → 类名 + `implements` + `mixin` 名集合，运行时沿 CLR 基类链匹配），`TypeCheckILHelper` 的 `is`/`as` 对接口目标查表；解释器 `ClassMetadata.IsAssignableTo` 沿父类 `TypeTemplate` 链判定；IL `as` 失败返回 null 不再抛 `InvalidCastException`，VM `as` 对已知类型名失败返回 null。探针 `is`/`as` 三模式一致（true/false/7/null）；回归 `InterfaceRuntimeCheckRetainedTests` 5 例。接口默认方法在现有探针中三模式已可用。
  - **处置（2026-12-13 批次 41，收口）**：① 接口类型参数：泛型特化类是新 CLR 类型且原未登记可赋值名——`GenericClassSpecializer.CreateSpecialization` 在 `CreateType` 后按模板登记类名 + `implements` + `with`；VM 的 `GenerateSpecializedClass` 声明特化类时补传 `ImplementsNames`/`MixinNames`（原先传 null）。`Box<int>() is Tagged` 修复前三模式 `true/false/false`，修复后一致。② 模块导出接口：IL 侧在当前 HEAD 已不复现（如实核销）；实测暴露 VM 的 `IsKnownVmTypeName` 只查主字节码文件，`plain as Greeter` 返回原值，已改为同时扫描已加载模块的接口/mixin/类名。探针 `/tmp/b41-iface/` 三模式逐行一致；回归 `InterfaceGenericAndModuleImportCrossModeTests` 4 例；全量 Backends 2199 通过 / 2 跳过 / 0 失败。新缺口（泛型接口实参作 `is` 目标）另记条目。

- [x] **静态工厂返回 null 仅解释器报类型错误**
  - **来源**：批次 12 类域去重（类实例化保留片段）。
  - **现象**：带类型注解的静态工厂返回 `null` 时，`-f` 抛类型错误，`-il`/`-vm` 正常返回。
  - **待办**：统一空值返回的类型检查。
  - **处置（2026-12-13 批次 26）**：返回值类型检查改为对引用类型注解（用户类、`string`、容器）接受 `null`，与声明赋值点一致；用户类会登记进类型族，`TypeAnnotationManager.IsTypeCompatible` 在族内比较前先按 `TypeChecker.AcceptsNullAnnotation` 放行，`IsKnownCustomTypeAnnotation` 增加静态类型注册表兜底。非可空值类型（`int` 等）仍报 `TYPE_ERROR`。三模式探针与回归 `CrossModeDefectsRetainedTests.NullReturn_AcceptedForReferenceAnnotations_AcrossAllThreeModes` 通过。

- [x] **装饰器错误语义三模式不一致**
  - **来源**：批次 13 函数域去重（装饰器保留片段）。
  - **现象**：非函数装饰器结果在 `-f`/`-il` 报 `INVALID_OPERATION_ERROR`、VM 报 `TYPE_ERROR`；包装函数签名不匹配时 `-f`/`-il` 报 `ARGUMENT_ERROR`、VM 打印 42；未定义装饰器为解释期 `NAME_ERROR`、IL 编译期报错；装饰 void 函数在 VM 报 `METHOD_NOT_FOUND_ERROR`、`-f`/`-il` 返回 6。
  - **待办**：统一装饰器的结果校验与错误码/错误阶段。
  - **处置（2026-12-13 批次 29）**：装饰器本身/其结果不是函数时三处包装路径（解释器 `FuncLangValue.Execution`、`FuncInitRuntimeExtensions`、`AsyncFuncInitRuntimeExtensions`）统一抛 `TYPE_ERROR`；包装函数签名不匹配三模式均为可捕获 `ARGUMENT_ERROR`；装饰 void 函数返回 `6`；未定义装饰器均为 `NAME_ERROR`。回归 `DecoratorErrorSemanticsCrossModeTests` 7 例。

- [x] **VM 无法从变量实参推断泛型类型参数**
  - **来源**：批次 13 函数域去重（泛型推断保留片段）。
  - **现象**：`identity(intVal)` 在 `-f`/`-il` 返回 5，VM 报 `INVALID_OPERATION_ERROR`；字面量实参推断三模式一致。
  - **待办**：补齐 VM 的变量实参泛型推断。
  - **处置（2026-12-13 批次 26）**：`TryInferTypeArgumentNames` 对「注解是类型参数本身、实参静态类型编译期未知」的类型参数改用动态占位 `any`（`f$any` 特化，跳过约束校验），VM 动态执行下与解释器按实际值实例化的语义一致；探针三模式逐行一致，回归测试见 `tests/Old8Lang.Tests.Backends/VirtualMachine/Generics/VMGenericImplicitVariableArgumentTests.cs`。

- [x] **解释器泛型推断不覆盖列表与表达式实参**
  - **来源**：批次 26 修 Todo 1595 时实测（VM 已支持，非本次范围）。
  - **现象**：`listVal <- [1, 2, 3]; identity(listVal)`、`identity(intVal + 2)` 在 `-il`/`-vm` 正常，`-f` 报「无法推断泛型函数」，原因是 `GenericTypeInference.GetTypeInfoFromValue` 只认基础值与类实例，复杂表达式按 `InferArgumentType` 的 default 分支返回 null。
  - **待办**：补齐解释器的容器/表达式实参推断，三模式对齐。
  - **处置（2026-12-13 批次 29）**：`GetTypeInfoFromValue` 增加数组/列表/字典字面量（按 `array`/`list`/`dict` 口径）与一元/二元运算的静态类型推断；比较/逻辑/成员判定得 `bool`，数值运算沿操作数类型，`^` 等 int/double 分歧组合返回 null。推断只读类型不执行表达式。回归 `GenericInferenceArgumentShapesRetainedTests` 3 例。

- [x] **泛型函数体内的类型参数局部变量三模式不一致**
  - **来源**：批次 26 修 Todo 1595 时实测（显式与省略类型参数都复现，与本次改动无关）。
  - **现象**：`func relay<T>(x:T) -> T { y:T <- x; return y }` 中 `relay<int>(v)` 在 `-il` 返回 9，`-f`/`-vm` 报「期望 T，但得到 int」——函数体内的 `T` 未按特化映射替换。
  - **待办**：特化时替换函数体内局部变量/参数的 `T` 注解（解释器与 VM）。
  - **处置（2026-12-13 批次 29）**：解释器 `VariateManager.ResolveGenericAnnotation` 按 `CurrentFunctionTypeArgumentMapping` 替换局部变量/循环变量/解构目标注解；IL `GenericTypeResolver.ResolveAnnotation` 与 VM `BytecodeVisitor.Generics` 按特化映射替换并保留可空/泛型/联合结构。显式/隐式类型参数、列表局部、可空注解三模式一致，`struct` 约束违反三模式 `TYPE_ERROR`；回归 `GenericBodyLocalAnnotationSpecializationTests` 5 例。

- [x] **函数调用/返回边界三模式差异**
  - **来源**：批次 13 函数域去重（调用边界保留片段）。
  - **现象**：`-> tuple` 返回在 IL 报 `TYPE_ERROR`；字符范围比较与字符串迭代在 IL 返回 0,0,11、VM 报 `INVALID_OPERATION_ERROR`；`^` 在 `-f`/`-il` 为 int、VM 为 double；读取未赋值全局在 `-f`/`-vm` 为 `NAME_ERROR`、IL 为编译期 `COMPILER_ERROR`；类字段初始化读取顶层变量被 VM 拒绝。
  - **待办**：统一上述边界的类型与错误阶段，登记 MODE_SUPPORT。
  - **进展（2026-12-13 批次 38）**：已解决两个子项——① VM 的 Char 比较（`< > <= >=`）补齐 Char 分支，字符范围比较三模式一致；② VM 类字段默认值支持引用顶层变量/表达式（首次实例化时按类层级与所属模块常量池求值）。`^` 的幂类型经复核已三模式一致（`TypeOf(2 ^ 3)=Int`、`TypeOf(2.0 ^ 3)=Double`）。见 batch38.md、test.md §8.73。
  - **进展（2026-12-13 批次 39）**：① IL 字符串 for-in 元素保持 `Char`（删除历史 char→string 改写，动态接收者的 Char 实例方法经 `CharLangValue` 分派），`c >= 'b'` 三模式一致；② VM 接受 `tuple<int,int>` 等泛型元组返回注解，按 `VmTupleShape` 逐项校验。剩余：裸 `(int,int)` 不是合法注解写法；未赋值全局的错误阶段差异（`-f`/`-vm` 运行期 `NAME_ERROR`、IL 编译期）属已知阶段差异。见 batch39.md、test.md §8.74。
  - **处置（2026-12-13 批次 49）**：残留两项裁决完成并登记 MODE_SUPPORT §第四十九批。① 裸 `(int,int)` 三模式均在解析期报 `SYNTAX_ERROR`（「表达式 'int' 不能作为独立语句使用」），合法写法为 `tuple<int,int>`，属写法问题而非模式差异；② 从未声明名字的读取三模式一致（`-f`/`-vm` 运行期 `NAME_ERROR`、`-il` 编译期拒绝），属已登记阶段差异。探针 `/tmp/b49p/tuple_ann.old8`、`unassigned_global2.old8`。顺带发现「先读后赋值」的 VM `null` 形态另立条目。

- [x] **全局变量先读后赋值在 VM 输出 `null`**
  - **来源**：批次 49 裁决调用/返回边界时探针顺带发现。
  - **现象**：`PrintLine(x)` 之后才 `x <- 5` 时，`-f` 报运行期 `NAME_ERROR 名称 'x' 未定义`、`-il` 编译期拒绝，而 VM 因模块级全局预声明输出 `null`。
  - **待办**：裁决 VM 全局预初始化为空值的语义是否保留（如保留则在 MODE_SUPPORT 明确登记，否则改为读取未赋值全局时报 `NAME_ERROR`）。
  - **处置（2026-12-13 批次 50 项 1）**：VM 构造时不再按 `BytecodeFile.GlobalVariables` 预建 null 槽位（`Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs` 初始化段），槽位改为首次写入（`StoreGlobal`/`SetGlobalValue`）时按需创建；读取未登记全局名经 `ResolveGlobalSlot`/`ResolveGlobalVmValue` 抛 `NameError`。契约：赋值前读取 → `-f`/`-vm` 运行期 `NAME_ERROR`「名称 'x' 未定义」（同码同文同位置 `1:11`）、`-il` 编译期拒绝（已登记阶段差异）；显式 `x <- null` 仍为合法空值，先赋值后读取不受影响。
  - **证据**：探针 `/tmp/b50p/read_before_assign.old8`（修复前 `-vm` 为 `null`）、`func_read_before_assign.old8`、`null_global.old8`、`assign_then_read.old8`；回归 `tests/Old8Lang.Tests.Backends/VirtualMachine/Execution/VMUnassignedGlobalReadCrossModeTests.cs`（4 例）。
  - **残留**：模块导入侧 `moduleGlobals` 预置字典未同步（模块内声明未赋值变量的跨模块导入可能仍得到 `null`），另立观察项。

- [x] **命名参数边界差异与 IL 静默错误值**
  - **来源**：批次 13 函数域去重（命名参数保留片段）。
  - **现象**：params 命名实参在 `-f`/`-il` 报 `ARGUMENT_ERROR`、VM 报 `TYPE_ERROR`；重复/冲突参数消息文本不同；全默认参数部分覆盖时 IL 返回错误值 949988840。
  - **待办**：统一命名参数错误码与消息，修复 IL 全默认部分覆盖的绑定。
  - **处置（2026-12-13 批次 23）**：解释器、IL、VM 的命名实参校验统一为同一顺序与同一 `ARGUMENT_ERROR` 消息（位置实参超量 → 重复命名 → params 命名 → 未知/冲突 → 缺失必需参数），默认值填充与 params 收集三端一致；IL 全默认部分覆盖的错误值由 `TypeInferenceVisitor` 对命名实参调用按 `object` 推断返回类型（原先按位置实参数量推导委托返回类型导致二次装箱）修复。IL 仍在编译期报错、解释器/VM 在运行期报错，属已登记的阶段差异。
  - **证据**：`/tmp/b23p/valid.old8` 三模式逐行一致（`h_b=703;h_1=108;h_0=708;g_0=0;g_3=3;m_c=129;m_ac=426`）；`/tmp/b23p2/params_named.old8`、`missing.old8` 三模式同码同文（`不支持对 params 参数 'xs' 使用命名参数`、`必需参数 'b' (第2个参数) 未提供值`、`期望最多 2 个参数，但实际提供了 3 个参数`）；回归 `NamedArgumentsAndListIndexCrossModeTests` 3/3。

- [x] **函数内循环变量覆写同名顶层变量**
  - **来源**：批次 13 函数域去重（高阶函数探针）。
  - **现象**：顶层标识符 `i` 被函数内循环变量改写为 0，三模式一致；改名后异常消失。
  - **影响**：不属于模式差异，但符合同名遮蔽语义疑问，需单独调查作用域隔离。
  - **待办**：确认为预期语义或修复函数/顶层作用域隔离。
  - **复核（2026-12-13 批次 37）**：当前版本不复现。`/tmp/b37/loop_scope.old8`（C 风格 `for i <- 0, i < 3, i <- i + 1`）与 `/tmp/b37/loop_scope3.old8`（`for i in [0, 1, 2]`）三模式均输出循环值后保持顶层 `i=100`；循环变量已在函数内独立绑定，判定为已由后续循环作用域修复覆盖。函数体内**语句赋值** `i <- 7` 改写同名顶层变量仍存在，属已登记的动态作用域问题（见「解释器函数/静态方法可见调用者局部变量」），不在本条范围。

- [x] **IL 装饰函数作为实参与 async 装饰器共存时 NAME_ERROR**
  - **来源**：批次 13 函数域去重（装饰器异步探针）。
  - **现象**：源码同时含 async 装饰器时，把装饰后的函数值作为实参传递，IL 报 `NAME_ERROR`；拆出异步装饰器用例后消失，未完全归约是前向引用限制还是 async 专属问题。
  - **待办**：定位 IL 装饰函数前向引用边界并给出统一错误。
  - **处置（2026-12-13 批次 37）**：根因是 `FuncLangValue.Run` 把调用方 `IsFunc` 置 true 后未还原；装饰器求值返回后，其后的顶层函数声明被登记为局部变量而非 `ImportInfos`。IL 装饰器转发委托 `IlRuntimeFunctions.InvokeByName` 只按 `ImportInfos` 查名，于是 `NAME_ERROR`。`restoreCallerState` 在正常与异常路径都还原调用方 `IsFunc`。
  - **证据**：async 装饰器在前、`@syncDec` 装饰函数作实参的用例三模式均通过 `Assert.Equal(11, apply(base, 5))`；新增 `DecoratedFunctionAsArgumentCrossModeTests` 2 例（有/无 async 装饰器）；test.md §8.72。

- [x] **await 位于 catch/finally 块的三模式差异**
  - **来源**：批次 14 async 域去重（await 保留片段）。
  - **现象**：解释器不完成 finally 内 await（`cleaned=false`、嵌套 finally 打印缺失、break-finally 计数 2）；VM catch 值为完整格式化错误文本且计数 2；IL 全部通过。
  - **处置（2026-12-13 批次 22）**：统一完成时序为「finally 完整跑完，待完成的 return/break/continue 在语句结束后生效」。解释器块执行器遇到待完成标志会在第一条语句后停下，`RunStandard` 进入 finally 前暂存并摘除标志、执行完再恢复（finally 自身产生的完成优先覆盖）。
  - **证据**：`/tmp/b22fin.old8` 三模式逐行一致：`catch=boom / in-catch=catch / in-finally=finally cleaned=true / work=true / breakFinally=12`；`AwaitPlacementCrossModeTests.FinallyAwaitCompletesInSameOrderInAllModes` 通过。

- [x] **defer 块内 await 的 IL 编译期报错**
  - **来源**：批次 14 async 域去重（await 保留片段）。
  - **现象**：`defer` 块内 await 在 `-f`/`-vm` 静默执行，IL 编译期抛含 "defer" 的 `CompilerException`。
  - **处置（2026-12-13 批次 22）**：裁决为解析期语言错误 `SYNTAX_ERROR`（defer 在函数退出时执行，没有可恢复的挂起点；解释器在函数退出时也会截断 defer 剩余语句）。`ParserContext` 记录 defer 体作用域深度（嵌套函数/lambda 不受影响），`PrimaryParser` 的 await 分支在 defer 体内报统一消息。
  - **证据**：`/tmp/b22defer.old8` 三模式同报 `SYNTAX_ERROR 语法错误：defer 块内不支持 await...`；`AwaitPlacementCrossModeTests.AwaitInsideDeferIsRejectedAtParseTimeInAllModes` 通过。

- [x] **`-> stream` 生成器被普通 for-in 消费的三模式差异**
  - **来源**：批次 14 async 域去重（async generator 保留片段）。
  - **现象**：等待消费者在 IL 报 `RUNTIME_ERROR` "Entry point was not found"，`-f`/VM 正常；未等待调用在 `-f`/IL 无输出、VM 有输出；错误/finally 路径解释器不置 `cleaned`、VM 报 `Int<Null` 崩溃。
  - **处置（2026-12-12）**：IL 普通 for-in 识别 `IAsyncEnumerable<object>` 并走 `IlAsyncLoopEnumerator.CreateBlockingEnumerator`，包装器显式实现 `IEnumerator, IDisposable`；解释器生成器异常逃逸时标记完成避免 finally 重放，`CloneForGenerator` 共享全局帧使 finally 写回可见；VM `Int<Null` 由 T237 槽位修复覆盖。三模式探针一致，回归 `StreamGeneratorConsumptionTests` 5/5。见 `changes/2026-12-12-Todo分阶段治理方案/test.md §8.11`。

- [x] **`stream <- async { yield }` 绑定的三模式差异**
  - **来源**：批次 14 async 域去重（解释器 async stream 保留片段）。
  - **现象**：`stream <- async { yield }` 解释器求和 6；IL async for-in 目标为 null；VM 报 `STATE_ERROR`。
  - **处置（2026-12-12）**：`TypeInferenceVisitor` 对 `async { }` 返回 `IAsyncEnumerable<object>`，使变量槽与普通/异步 for-in 分支一致；同一程序多个匿名 async 块的 IL 启动器类型名补 Guid 去重。普通 for-in、`async for-in`、break/异常清理三模式均得 `sum=6`。见 `changes/2026-12-12-Todo分阶段治理方案/test.md §8.12`。

- [x] **空字面量 `{}` 按字符串 key 赋值的三模式错误形态**
  - **来源**：批次 14 async 域去重（async 函数流形状探针）。
  - **现象**：异步函数内 `results <- {}` 后按字符串 key 赋值，解释器 `TYPE_ERROR`（`ListLangValue.Set` 需 Int）、IL String→Int 转换错误、VM key 格式错误；`{}` 是列表字面量而非字典。
  - **待办**：统一 `{}` 的类型推断与按 key 赋值的错误消息。
  - **处置（2026-12-13 批次 23）**：`{}` 仍按列表字面量处理（字典形态由 `:dict` 注解显式声明），字符串下标赋值三模式统一为可捕获的 `TYPE_ERROR`：IL 的 `SetStatement` 对 Array/List 走 `IlIndexHelper.SetArrayItem/SetListItem`（非整数键报 `TypeError("IntValue", 实际类型名)`），VM 的 `GetIndex`/`SetIndex` 统一经 `ToIntIndex` 并移除先于它的旧守卫。
  - **证据**：`/tmp/b23p/emptyb.old8` 三模式逐行一致：`caught / 类型不匹配: 期望 IntValue，但得到 StringLangValue / done`；回归 `NamedArgumentsAndListIndexCrossModeTests.EmptyListStringKeyAssignment_IsCatchableTypeErrorWithIdenticalMessage`。

- [x] **await WhenAny 的跨模式返回形态差异**
  - **来源**：批次 14 async 域去重（TaskAPI/await 探针）。
  - **现象**：Delay+FromResult 混合 WhenAny 在 IL 抛 `DelayPromise`→`Task<object>` 转换错误；两异步函数 WhenAny 后 IL 返回 Task（可二次 await），解释器/VM 返回首值（await 报 "await 只能用于 Task 类型，实际类型为 String"）。
  - **待办**：统一 WhenAny 的返回类型与 await 语义。
  - **处置（2026-12-13 批次 19）**：`DotOperatorILHelper.RuntimeWhenAny` 收集内层 `Task`/`TaskLangValue`，待首个完成后按 `Task<object>` 解出结果值（非结果 Task 返回 null），IL 生成类型改 `Task<object>`，`TypeInferenceVisitor` 的 `WhenAny` 返回类型同步。探针 `/tmp/b19b/whenany_mixed.old8`、`whenany_async.old8` 三模式均输出 `x/done`、`fast/fast`；回归 `AsyncShapeUnificationRegressionTests` 前两例。

- [x] **嵌套异步异常 catch 值形态差异**
  - **来源**：批次 14 async 域去重（TaskAdvanced 保留片段）。
  - **现象**：解释器 catch 值含 ANSI 格式化错误 + 位置 + 调用栈，IL 为纯 message，VM 把错误当返回值时 `TYPE_ERROR`。
  - **待办**：统一异步异常对象在 catch 中的可观察形态。
  - **处置（2026-12-13 批次 19）**：三模式 catch 值统一为语言错误值：`Message` 取 `FriendlyMessage` 首行裸文本（无 ANSI/位置/栈），`ErrorCode` 保留语言错误码；解释器 `ErrorLangValue.Message`、VM `VMValueFormatter` 与 IL `ExceptionWrapper.Message` 口径一致，错误值作为异步返回值不再触发 `TYPE_ERROR`。探针 `/tmp/b19b/async_nested_catch3.old8` 三模式 `除零错误/ZERO_DIVISION_ERROR/除零错误`；回归 `AsyncShapeUnificationRegressionTests.NestedAsyncException_CaughtValue_ExposesPlainMessageAndErrorCode`。

- [x] **同一异步函数内多个 async 生成器的 VM 崩溃**
  - **来源**：批次 14 async 域去重（生成器探针）。
  - **现象**：同一异步函数内并存多个 async 生成器时 `-f`/IL 正常，VM 报 `Int<Null` 比较 / `Null%Int`。
  - **处置（2026-12-12）**：生成器函数体在 VM 中单开作用域帧（`_scopes.Push(new Scope(null))`），参数槽从 0 起与 `Arguments[i] -> Locals[i]` 对齐；`BytecodeVisitor` 直接用 `node.Block` 取代反射取值。多生成器探针 `a=9`、`b=0,1,2` 三模式一致，`VMGapRegressionTests` 覆盖。见 `changes/2026-12-12-Todo分阶段治理方案/test.md §8.13`。

- [x] **同步生成器管线 filter 在 IL/VM 丢失过滤**
  - **来源**：批次 14 async 域去重（Interpreter 管线保留片段）。
  - **现象**：`filter(source())` 管线解释器得偶数平方和 220，IL/VM 求全部 1..5 得 15。
  - **待办**：修复 IL/VM 生成器管线中 filter 的组合。
  - **处置（2026-12-13 批次 19 复测）**：按同一形状（source/filter/transform 三层生成器，偶数平方和 220）在当前 HEAD 三模式均通过，缺陷已被前批生成器改动收口；新增回归 `GeneratorPipelineFilterCrossModeTests` 防止回退。无需代码改动。

- [x] **IL `Task.WhenAny([...]).Result` 对 TaskCompletionSource 任务返回空值**
  - **来源**：批次 49 async 探针（批次 14 未探针项补探）。
  - **现象**：`Task.WhenAny([fastTcs.Task, slowTcs.Task]).Result` 在 `-f`/`-vm` 输出 `fast`，`-il` 输出空串；`await Task.WhenAny(...)` 形态已一致，只有先赋值再 `.Result` 暴露。
  - **处置（2026-12-13 批次 49）**：两处根因——① `StaticClassCompiler.CompileTaskWhenAny` 直接调 CLR `Task.WhenAny(Task<object>[])` 返回 `Task<Task<object>>`（内层任务），改为与成员调用路径共用 `RuntimeWhenAny`；② `RuntimeWhenAny` 只按 `Task<object>` 取结果，而语言任务 `TaskCompletionSource().Task` 是 `Task<LangValueType>`，被判成无结果任务退化为 `VoidLangValue`，改为 await 后按实际泛型任务反射取 `Result`。无结果任务仍保留 `VoidLangValue`（批次 46 契约不变）。
  - **证据**：`/tmp/b49p/whenany_dbg.old8` 三模式 `type=String / [fast]`；回归 `TaskFactoryValueCrossModeTests.WhenAnyCompletedSource_ResultIsFirstCompletedValueAcrossModes`；Task/WhenAny 相关 25 例与 `ApiTaskStaticClassConformanceTests` 25 例全过。

- [x] **async 域保留用例的未探针项**
  - **来源**：批次 14 async 域去重（dossier `unverified`）。
  - **现象**：解释器 TaskAPI 7 个墙钟/调度方法、`AsyncFunction_WithException` 运行时值内部观测、TaskDelay 墙钟与 DelayWithCancellation、IL `AwaitWithTaskWhenAny`、生成器 Prime/Factorial/Caching/External/ComplexDataStructures 代表化、VMAsyncGeneratorDebug 字节码元数据断言，均未做语言级三模式复现。
  - **待办**：需要时补确定性探针再决定是否收敛。
  - **处置（2026-12-13 批次 49）**：语言级探针补齐——`Task.Delay(10)`+`Wait`、`Task.Delay(10, token)`、`await Task.WhenAny`、生成器 primes/factorials/caching 代表项三模式一致；`WhenAny(...).Result` 暴露出 IL 空值缺陷，已单列并修复。剩余 `AsyncFunction_WithException` 与 `VMAsyncGeneratorDebug` 属后端运行时值/字节码元数据内部观测，不是语言级契约差异，保留各后端自身断言，不做跨模式复现。见 test.md §8.83。

- [x] **IL 异步函数把分支内首次赋值的变量提升到函数作用域**
  - **来源**：批次 49 async 探针顺带发现（`/tmp/b49a/isolate_async_branch_nodelay.old8`）。
  - **现象**：`async func choose(flag) { if flag { result <- "fast" } else { result <- "slow" } return result }` 在 `-il` 输出 `cond[fast]/cond[slow]`，`-f`/`-vm` 报 `NAME_ERROR 名称 'result' 未定义`；同形同步函数三模式均拒绝（IL 编译期）。
  - **待办**：裁决分支内首次赋值的作用域（应沿用同步/解释器/VM 的块作用域），修正 IL 异步状态机的变量提升。
  - **处置（2026-12-13 批次 50，B2）**：IL 异步状态机新增词法可见集合 `_visibleVariableNames`：分支/循环体内首次赋值的变量退出块后不再参与名字解析，`-il` 在编译期报 `变量 'x' 未声明`，与 `-f`/`-vm` 的 `NAME_ERROR` 及同步函数 IL 行为一致；同因顺带修正 `while` 体首赋变量与 `for` 循环变量的泄漏。`IAsyncStateMachineGenerator` 增加可见集合快照/恢复契约，`LocalManager.PushBlockScope/PopBlockScope` 一并快照。探针修复前 `-il` 输出 `cond[fast]`，修复后编译拒绝且错误含变量名。回归 `AsyncBlockScopeCrossModeTests`（6 例），Backends 全量 2399 通过 / 2 跳过。见 `test.md §8.84`。

- [x] **数组+列表混合拼接在 IL 返回垃圾整数**
  - **来源**：批次 15 集合域去重（集合拼接保留片段）。
  - **现象**：`Array + List` 在 `-f`/`-vm` 报 `INVALID_OPERATION_ERROR`（消息分别为「加法」「Array 和 List 加法」），`-il` 返回任意 int（探针两次得到 1668504 / -2116422232）。
  - **处置（2026-12-13 批次 22 集合代理）**：Array/List 的 `Plus` 共用 `LangCollectionOperations.AdditionMismatchMessage`，IL 非数值静态类型操作数改走语言层加法，三模式统一 `INVALID_OPERATION_ERROR 无法对类型 Array 和 List 执行加法`。
  - **证据**：`CollectionSemanticsCrossModeTests.MixedArrayAndListAddition_RejectedWithSameErrorInAllModes` 三模式通过；Batch 22 test.md §8.48。

- [x] **字典/列表相等性三模式不一致**
  - **来源**：批次 15 集合域去重（DictionaryTests/ListTests 保留）。
  - **现象**：内容相等的字典/列表在 `-f` 为 true、`-il`/`-vm` 为 false（探针 p19）；`TryGet` 未进入 API 目录。
  - **处置（2026-12-13 批次 22 集合代理）**：新增 `LangCollectionEquality.DeepEquals`，数组/列表/字典按内容深度比较（嵌套、混合元素、字典键序无关），类型不同仍不相等；IL 的集合静态类型与 object 动态操作数都走该入口。`TryGet` 已是 `API-INS-124`（Dictionary `GetOrElse`）的别名，目录无需新增。
  - **证据**：`CollectionSemanticsCrossModeTests.CollectionEquality_*` 三模式通过；Batch 22 test.md §8.48。

- [x] **VM 双参数比较器 `SortBy((a,b)->b-a)` 报参数缺失**
  - **来源**：批次 15 集合域去重（ListTests 保留）。
  - **现象**：`-f`/`-il` 正常，VM 报 `ARGUMENT_ERROR` 参数 'b' 未提供值（探针 p20）。
  - **处置（2026-12-13 批次 22 集合代理）**：VM 的 `SortBy` 按委托形参数量选择排序重载，双参数按比较器排序、单参数仍按选择器升序。
  - **证据**：`CollectionSemanticsCrossModeTests.SortBy_*` 三模式通过；Batch 22 test.md §8.48。

- [x] **切片赋值/删除与反向切片三模式差异**
  - **来源**：批次 15 集合域去重（SliceTests 保留）。
  - **现象**：切片赋值/删除在 `-f` 生效、`-il` 静默无操作、`-vm` 编译失败（不支持的赋值左侧 `SliceExpression`）；`text[14::-1]` 在 `-f` 完整反转、`-il`/`-vm` 为空；元组切片 ToStr 在 `-f`/`-vm` 为 `(…)`、`-il` 为 `[…]`。
  - **待办**：统一切片写与反向切片支持，统一元组切片格式。
  - **进展（2026-12-13）**：反向切片已统一——省略起点/终点时 IL/VM 按步长方向补默认边界（反向：末尾 → 开头之前，哨兵 -1 保留），`text[14::-1]`、`xs[::-1]`、`xs[4::-1]` 三模式一致；VM 顺带把步长 0 统一为 `INVALID_OPERATION_ERROR`。回归 `CollectionSemanticsCrossModeTests.ReverseSlice_WithOmittedBounds_MatchesInterpreterInAllModes`，见 test.md §8.51。
  - **进展（2026-12-13 批次 23）**：切片赋值/删除已三模式统一——IL 的 `SetStatement` 与 VM 的赋值降级到共享 `SliceAssignmentRuntime.Assign`（Runtime/Execution），列表支持替换/插入/空右侧删除与省略边界，数组只允许等长替换，字符串不可写，步长非 1 报 `INVALID_OPERATION_ERROR`；探针 `/tmp/b23s/slice.old8` 三模式逐行一致，回归 `SliceAssignmentCrossModeTests`。
  - **处置（2026-12-13 批次 23 收口）**：元组切片 ToStr 已统一——`CollectionHelper.Slice` 对 `ITuple` 切片后用 `CreateNativeTuple` 重建原生 ValueTuple，`VMValueFormatter` 对 `ITuple` 按 `(…)` 展开（字符串元素带引号）并在嵌套集合分支中识别原生元组。
  - **证据**：`/tmp/b23c/tuple_slice.old8` 三模式逐行一致（`(2, 3)/(2, 3)/(1, 2)/[2, 3]/[2, 3]`）；回归 `TupleAndDictionaryCrossModeContractTests`。

- [x] **元组索引赋值/比较器排序/相等性与 `-> tuple` 返回差异**
  - **来源**：批次 15 集合域去重（TupleTests 保留）。
  - **现象**：元组索引赋值在 `-f` 生效、`-vm` 报 `TYPE_ERROR` 无法对类型 Tuple 执行索引赋值、`-il` 生成无效程序；`Sort(comparator)` 被 VM 忽略；长度相同仅末元素不同的元组相等性仅在 `-il` 为 true；`-> tuple` 返回在 `-il` 报 `TYPE_ERROR` 期望 `ValueTuple\`2`。
  - **待办**：统一元组可变性、排序比较器、相等性与返回类型校验。
  - **进展**：元组索引赋值的 IL 无效程序已改为编译期 `INVALID_OPERATION_ERROR`，VM 维持 `TYPE_ERROR`；解释器仍允许写入元组，可变性统一留待 E4；排序比较器、相等性、`-> tuple` 返回未动。证据见 test.md §8.8。
  - **进展（2026-12-13 批次 23）**：元组索引赋值已只读化，三模式统一 `TYPE_ERROR 无法对类型 Tuple 执行索引赋值`（解释器在索引赋值分支拒绝 `TupleLangValue`，IL 由 `INVALID_OPERATION_ERROR` 改 `TypeError`）；探针 `/tmp/b23tup/idx.old8` 三模式一致，回归 `E2ExecutionIntegrityRegressionsTests` 新增解释器用例并收紧 IL 断言。见 test.md §8.53。
  - **处置（2026-12-13 批次 23 收口）**：`Sort(comparator)` 在 VM 走 `SortNative + BuildVmComparison` 后按比较器排序；元组相等性在 IL 改由 `ComparisonOpHelper.IsValueTupleType` 识别原生 `ValueTuple` 并调用 `IlValueBridge.ValuesEqual`（语言层逐元素递归比较），不再用 `ceq`；`-> tuple` 返回注解在 `TypeInferenceVisitor` 映射为 `typeof(object)`，不再按 `ValueTuple\`2` 校验。
  - **证据**：`/tmp/b23t/t.old8` 三模式逐行一致（`[3, 2, 1];[1, 2, 3];[5, 2];1;9;`）；`/tmp/b23c/tuple_eq.old8` 三模式一致（`false/true/false/false/true/false`）；回归 `TupleCrossModeConsistencyTests` 与 `TupleAndDictionaryCrossModeContractTests`。

- [x] **单标识符字典 for-in 的 `pair[1]` 在 IL 越界**
  - **来源**：批次 15 集合域去重（VMDictionaryTests 保留）。
  - **现象**：`for pair in dict` 时 `pair[1]` 在 `-f`/`-vm` 得 30，`-il` 报 `INDEX_ERROR` 索引 1 超出范围 `[0, 0]`（探针 p06h）；双标识符与 `pair[0]` 一致。
  - **待办**：统一单标识符字典迭代的键值对形态。
  - **处置（2026-12-13 批次 23）**：IL 的单标识符 for-in 迭代项改由 `ForInStatementRuntimeExtensions.Compiler` 构造 `ValueTuple<object, object>` 键值对（原先只包装键），字典与列表路径一致；普通与 async for-in 两处同步。
  - **证据**：`/tmp/b23c/dict_pair.old8` 三模式逐行一致（`a 10 b 20 a 10 b 20`）；回归 `TupleAndDictionaryCrossModeContractTests`。

- [x] **IsInstanceOf 继承判断三模式不一致**
  - **来源**：批次 16 反射/诊断域去重（VMReflectionTests 保留片段）。
  - **现象**：`IsInstanceOf(Dog(), "Animal")` 在 `-f` 为 false、`-il` 为 true、`-vm` 为 false；`Docs/API_REFERENCE.md` 要求精确类名匹配。
  - **待办**：统一为精确匹配语义，IL 不应返回 true。
  - **处置（2026-12-13 批次 23）**：按 API_REFERENCE 定为精确类名匹配；`ReflectionHelper.IsInstanceOf` 对原生 CLR 对象只比较自身类型名，移除基类链与接口遍历。探针 `/tmp/b23r/isinstanceof.old8` 三模式均 `false/true/false`，回归 `ReflectionSemanticsCrossModeTests`。

- [x] **HasMember 对静态成员三模式不一致**
  - **来源**：批次 16 反射/诊断域去重（反射 API 用例）。
  - **现象**：静态 `count`/`increment` 的 `HasMember` 在 `-f` 为 false,false，`-il`/`-vm` 为 true,true。
  - **待办**：明确静态成员是否应被 HasMember 命中并统一三模式。
  - **处置（2026-12-13 批次 23）**：裁决为「包含静态成员」（与 `GetMemberInfo` 的 `isStatic` 属性及 IL/VM 现状一致）；`ReflectionHelper.HasMember` 与解释器 `HasMemberFunction` 增加静态成员判断，`ClassMetadata` 新增 `StaticMemberNames`，`TypeTemplate` 递归（含父类）收集静态字段/方法名。探针 `/tmp/b23r/hasmember*.old8` 三模式均 `true,true,true,true,false` 且继承静态成员为 true，回归 `ReflectionSemanticsCrossModeTests`。

- [x] **GetMemberInfo 对实例在 IL 报「对象不是类实例」**
  - **来源**：批次 16 反射/诊断域去重（既有 known defect `API-GLB-011-N1`，本批扩展字段探针）。
  - **现象**：`-f`/`-vm` 对方法与字段返回描述字典，`-il` 报 `RUNTIME_ERROR` 对象不是类实例。
  - **待办**：修复 IL 的实例成员反射。
  - **处置（2026-12-13 批次 14 复检关闭，与上文批次 10 条目重复）**：`API-GLB-011-N1` 在 strict 档为
    `UNEXPECTED_PASS`，三模式输出均 `bar|method|true` / `x|field|true`；已删除该用例的
    `KnownDefectLink`（原指向 2026-12-08 方案 test.md），不再作为已知缺陷。

- [x] **GetType 缺失类型三模式错误不一致**
  - **来源**：批次 16 反射/诊断域去重（TypeLangValueReflectionRetainedTests 保留）。
  - **现象**：不存在的类名在 `-f` 报 `INVALID_OPERATION_ERROR`、`-il` 报 `RUNTIME_ERROR`、`-vm` 返回 `IsClass=false` 的类型值而不报错。
  - **处置（2026-12-13 批次 22）**：IL 的 `ReflectionHelper.GetType` 改抛 `InvalidOperationError`（位置取最近语句标记）；VM 的 `GetType` 先按类/接口/mixin 校验，再抛同码错误，不再静默返回类型值。
  - **证据**：`/tmp/b22refl_type.old8` 三模式均 `INVALID_OPERATION_ERROR 找不到类型: NoSuchType`；`ReflectionMetadataCrossModeTests` 通过。

- [x] **TypeValue.IsInterface 对接口在 VM 返回 false**
  - **来源**：批次 16 反射/诊断域去重（TypeLangValueReflectionRetainedTests 保留）。
  - **现象**：`GetType("IDrawable").IsInterface()` 在 `-f`/`-il` 为 true，`-vm` 为 false。
  - **处置（2026-12-13 批次 22）**：接口不是运行期值、没有全局槽位；`IVirtualMachine` 新增 `GetInterfaces()`，VM 从字节码接口声明回查，`IsInterface` 在类元数据缺失时回落到该表。
  - **证据**：`/tmp/b22refl_iface.old8` 三模式 `true/false/true`。

- [x] **GetFunctionInfo 函数对象三模式不一致**
  - **来源**：批次 16 反射/诊断域去重（反射 API 用例）。
  - **现象**：`-f` 返回 `user_function/named`，`-il` 报 `RUNTIME_ERROR` 需要全局函数名或函数对象，`-vm` 报暂不支持类方法反射。
  - **待办**：统一函数对象反射行为。
  - **处置（2026-12-13 批次 24）**：IL 创建委托时把方法名与形参 AQN 登记到 Runtime `FunctionReflectionRegistry`；`GetFunctionInfo` 的 Delegate 分支按登记生成 `name`/`type` 等常规字段。回归 `ReflectionMetadataCrossModeTests`（5 例），证据见治理方案 test.md §8.59。

- [x] **GetFunctionInfo 全局函数的 parameters 在 IL 缺失**
  - **来源**：批次 16 反射/诊断域去重（反射 API 用例）。
  - **现象**：全局函数信息中的 `parameters` 在 `-f`/`-vm` 存在，`-il` 抛 `KEY_ERROR`。
  - **待办**：IL 返回完整参数元数据；共享用例暂只断言 name/type。
  - **处置（2026-12-13 批次 24）**：`CreateGlobalFunctionInfoDict` 依据 `FunctionReflectionRegistry` 写入 `parameters`；三模式键集合一致。回归同 `ReflectionMetadataCrossModeTests`。

- [x] **GetClassInfo 独立类 baseClass 在 IL 为 "LangObject"**
  - **来源**：批次 16 反射/诊断域去重（反射 API 用例）。
  - **现象**：独立类的 `baseClass` 在 `-f`/`-vm` 为 null，`-il` 为 `"LangObject"`。
  - **处置（2026-12-13 批次 22）**：IL 把「未写父类」与「显式 `extends LangObject`」都生成为 LangObject 基类；编译期用 `ConditionalWeakTable` 登记源码声明的父类名（`ReflectionHelper.RegisterDeclaredBaseClass`），`GetClassInfo` 优先用登记值，未登记时把 `LangObject` 基类视为无父类。
  - **证据**：`/tmp/b22refl_base.old8` 三模式 `true/Animal/LangObject`；IL 持久化重载不经过登记表，显式 `extends LangObject` 的 baseClass 可能回落为 null（残余风险，未单独实测）。

- [x] **GetTypeInfo 继承字段在 IL 缺失**
  - **来源**：批次 16 反射/诊断域去重（反射 API 用例）。
  - **现象**：`Dog` 的 fields 数量在 `-f`/`-vm` 为 2，`-il` 为 1（漏掉继承字段）。
  - **待办**：IL 类型信息的字段集合包含继承字段；共享用例暂用独立类。
  - **处置（2026-12-13 批次 24）**：`ReflectionHelper` 生成类型字段表时沿 `BaseType` 链合并父类字段，IL 的 `GetTypeInfo` 与解释器/VM 字段集一致。回归 `ReflectionMetadataCrossModeTests`。

- [x] **GetAllTypes 含接口时 VM 数量不符**
  - **来源**：批次 16 反射/诊断域去重（反射 API 用例）。
  - **现象**：1 个接口 + 2 个类时 `Len(GetAllTypes()) >= 3` 在 `-f`/`-il` 为 true，`-vm` 为 false。
  - **处置（2026-12-13 批次 22）**：`VMReflectionHelper.GetAllClassNames` 改为 `GetAllTypeNames`，在类之外并入字节码声明的接口与 mixin；VM 顺序为「全局表类 → 接口 → mixin」，只保证集合内容与解释器一致。
  - **证据**：`/tmp/b22refl_iface.old8` 三模式 `Len(GetAllTypes()) >= 2` 为 true。

- [x] **元组越界错误类型三模式不一致**
  - **来源**：批次 16 反射/诊断域去重（RuntimeTypeErrorRetainedTests 保留）。
  - **现象**：元组越界在 `-f` 报 `INVALID_OPERATION_ERROR`、`-il` 编译期 `InvalidOperationException`、`-vm` 报 `INDEX_ERROR`。
  - **待办**：统一错误阶段与错误码。
  - **进展（2026-12-12）**：本批未处理。IL 在常量元组越界时于编译期抛 `InvalidOperationException`（`DotOperatorILHelper`），改为运行期发射需重做该访问路径，风险较高；留待单独方案，解释器/VM 现状见上。
  - **处置（2026-12-13 批次 24）**：契约定为运行期 `INDEX_ERROR`。IL 常量索引改走 `IlIndexHelper.GetTupleItem` 运行期边界检查（不再编译期抛 CLR 异常），解释器 `TupleLangValue` 越界改抛 `IndexError`，消息统一 `索引越界: 索引 N 超出范围 [0, M]`。回归 `TupleIndexAndCreateInstanceErrorTests`。

- [x] **非法转换错误类型三模式不一致**
  - **来源**：批次 16 反射/诊断域去重（RuntimeTypeErrorRetainedTests 保留）。
  - **现象**：非法 `int("...")` 在 `-f`/`-il` 报 `FORMAT_ERROR`，`-vm` 报 `CAST_ERROR`。
  - **待办**：统一转换错误码。
  - **处置（2026-12-12）**：`int("abc")` 三模式均为 `CAST_ERROR`（新增 `CastError(SourcePosition, message)` 重载；IL 委托包装捕获 `FormatException` 转 `CastError`）。回归 `CrossModeDefectsRetainedTests.StructuredErrorContracts_AreConsistentAcrossModes`，见 test.md §8.28。

- [x] **调用未定义函数错误类型三模式不一致**
  - **来源**：批次 16 反射/诊断域去重（RuntimeTypeErrorRetainedTests 保留）。
  - **现象**：`-f`/`-il` 报 `NAME_ERROR`，`-vm` 报 `METHOD_NOT_FOUND_ERROR`。
  - **待办**：统一为 `NAME_ERROR`。
  - **处置（2026-12-12）**：VM 全局函数分派的位置实参与命名实参路径在函数不存在时改抛 `NameError(position, name)`（此前 `MethodNotFoundError`），三模式均为 `NAME_ERROR`。见 test.md §8.28。

- [x] **null 接收者错误类型三模式不一致**
  - **来源**：批次 16 反射/诊断域去重（SYN-OP-007-N4 只断言可捕获）。
  - **现象**：成员/方法访问时 `-f` 报 AttributeError、`-il` 为 ExceptionWrapper、`-vm` 为 NullReferenceError；索引时 `-f` 报 InvalidOperationError、`-vm` 报 TypeError。
  - **待办**：统一 null 接收者的错误码与消息。
  - **处置（2026-12-12）**：`NullLangValue.Dot` 改抛 `NullReferenceError`（成员/方法访问），解释器索引分支、VM `Index` 指令与 `IlIndexHelper` 的 null 目标统一抛 `NULL_REFERENCE_ERROR`。三模式成员调用与索引均为 `NULL_REFERENCE_ERROR`。回归 `CrossModeDefectsRetainedTests.StructuredErrorContracts_AreConsistentAcrossModes`，见 test.md §8.28。

- [x] **IL 对字符串/布尔/字典算术不抛错**
  - **来源**：批次 16 反射/诊断域去重（TypeErrorsRetainedTests 保留）。
  - **现象**：`"hello"-1`、`"hello"/2`、`true+1`、`dict+dict` 在 `-f`/`-vm` 报 `INVALID_OPERATION_ERROR`，`-il` 返回任意值；`array*2` 在 IL 抛 ExceptionWrapper。
  - **待办**：IL 对不支持的类型组合统一抛 `INVALID_OPERATION_ERROR`。
  - **处置（2026-12-12 批次 13）**：与批次 4/16 同类项一并修复，IL 非数值静态类型的算术改走语言层分派。探针 `"hello"-1`、`"hello"/2`、`true+1`、`dict+dict`、`dict-dict`、`[1,2]*2` 三模式均 `INVALID_OPERATION_ERROR`。见 batch13.md §3。

- [x] **浮点/字符串作数组索引三模式不一致**
  - **来源**：批次 16 反射/诊断域去重（UnexpectedInputsRetainedTests 保留）。
  - **现象**：`arr[1.5]` 在 `-f` 报 TypeError、`-il` 生成无效程序、`-vm` 不抛错；`arr["x"]` 在 `-f` 报 TypeError、`-vm` 抛 FormatException。
  - **待办**：统一索引类型校验。
  - **处置**：IL 索引发射对非 int 静态类型改发 `IlTypeErrors.ThrowIndexTypeMismatch`（运行期 TYPE_ERROR）；VM `GetIndex`/`SetIndex` 对数组/列表/字符串/元组校验 int/long 索引。三模式均捕获 TypeError，回归 `E2ExecutionIntegrityRegressionsTests.T261_*`，见 test.md §8.8。

- [x] **Len(42) 三模式不一致**
  - **来源**：批次 16 反射/诊断域去重（诊断用例）。
  - **现象**：`Len(42)` 在 `-f` 报 InvalidOperationError、`-il` 编译期报 `INVALID_OPERATION_ERROR`、`-vm` 不抛错。
  - **待办**：VM 对不可取长度值报错并统一阶段。
  - **处置（2026-12-12）**：复核 `Len(42)` 三模式均为 `INVALID_OPERATION_ERROR`（解释器/VM 运行期，IL 编译期；消息分别为「42 不是列表类型」与「类型 Int32 没有 Length 或 Count 属性」）。错误码一致，阶段差异已在 MODE_SUPPORT 记录，本条核销。

- [x] **CreateInstance 缺少必需 init 参数时 IL 仍返回实例**
  - **来源**：批次 16 反射/诊断域去重（反射 API 用例）。
  - **现象**：对含必需 `init` 参数的类调用 `CreateInstance("X", {})`，`-f`/`-vm` 报 `ARGUMENT_ERROR`，`-il` 返回实例。
  - **待办**：IL 校验构造参数数量；共享用例暂只用无 init 的类创建实例。
  - **处置（2026-12-13 批次 24）**：`CreateInstance` 在 Runtime 统一校验必需 `init` 形参数量，不足时抛 `ArgumentError`（IL 不再返回半初始化实例）。回归 `TupleIndexAndCreateInstanceErrorTests`。

- [x] **VM 不支持 `is null` 与 `is not <类型>`，IL `is null` 结果错误**
  - **来源**：批次 17 表达式域去重（AsIsExpressionTests 删除前逐方法核对）。
  - **现象**：`n is null` 在 `-f` 为 true、`-il` 为 false、`-vm` 报「类型检查运算符 'is' 的右操作数必须是类型名称，实际为: ScalarLiteralExpression」；`a is not string` 在 `-f`/`-il` 为 true，`-vm` 同样报右操作数错误。
  - **处置（2026-12-12）**：VM 右操作数为 null 字面量时改发 `IsNull`（`is not` 再取反）；IL `TypeCheckILHelper` 识别 `NullLangValue`/`LiteralKind.Null`，装箱左值后与 `ldnull` 做 `ceq`（`is not` 取反）。`x is null`/`x is not null`/`x is not int` 三模式一致。回归 `CrossModeValueSemanticsTests.NullIdentityCheck_MatchesAcrossAllThreeModes`。见治理方案 test.md §8.15。

- [x] **Match 无匹配分支错误三模式不一致**
  - **来源**：批次 17 表达式域去重（Match 相关文件删除前核对）。
  - **现象**：无分支命中时 `-f` 报 `INVALID_OPERATION_ERROR`（含值信息）、`-il` 报 `RUNTIME_ERROR`（NullReferenceException 文本）、`-vm` 只输出「Match 表达式没有匹配的分支」。
  - **待办**：统一错误码、阶段与消息。
  - **处置（2026-12-12）**：与前述 match 条目同一处修复，详见 test.md §8.28。

- [x] **VM 双精度等值比较与解释器/IL 不一致**
  - **来源**：批次 17 表达式域去重（Conformance `SYN-OP-001-N5` 因此使用 VM ModeOverride）。
  - **现象**：`(0.1 + 0.2) == 0.3` 在 `-f`/`-il` 为 false，`-vm` 为 true。
  - **待办**：统一双精度比较语义（按 IEEE 精确位比较或统一容差）。
  - **处置（2026-12-12）**：VM `Equals(VmValue, VmValue)` 的双精度分支改为精确比较，`(0.1 + 0.2) == 0.3` 三模式均为 `false`，`3 == 3.0` 仍为 `true`；`SYN-OP-001-N5` 的 VM `ModeOverrides` 已移除。回归 `CrossModeDefectsRetainedTests.DoubleEquality_IsExactAcrossModes`，见 test.md §8.28。

- [x] **字面量接收者方法调用三模式均失败**
  - **来源**：批次 17 表达式域去重（转换方法用例核对时发现）。
  - **现象**：`42.ToStr()` 在 `-f`/`-il` 报 `NAME_ERROR`、`-vm` 报 `METHOD_NOT_FOUND_ERROR`；改为变量接收者（`iv <- 42; iv.ToStr()`）三模式均正常。
  - **待办**：确认是否为设计限制；若应支持，统一解析与方法分派。
  - **进展（2026-12-12）**：本批未处理，需先裁决字面量接收者是否属语法；三模式现状见上。
  - **处置（2026-12-13 批次 24）**：裁决为支持的语法。词法 `LangToken.IsFractionPoint` 只在 `.` 后接数字/指数时才并入小数，后接标识符则按成员访问分词，`42.ToStr()`、`"abc".Length()` 三模式一致。回归 `VoidLiteralAndLiteralReceiverCrossModeTests` 与 Parser `VoidBodyAndLiteralReceiverParsingTests`。

- [x] **三个手动脚本的仓库根定位在测试目录迁移后失效（2026-12-12 已修复）**
  - **处置**：三处分别改为 `../../..`、`../../../..`、`../../../../..`，`prepare-dlls.sh` 目标路径同步为 `tests/TestFiles/Integration/Projects/<fixture>/...`，README 命令改为仓库根调用；`bash -n` 与上溯实测均落在含 `Old8Lang.sln` 的仓库根。证据见治理方案 test.md §7。
  - **来源**：2026-12-12 应用/扩展库目录调整核对路径时发现（早于本次调整存在）。
  - **现象**：`tests/TestFiles/Conformance/run_conformance_tests.sh` 的 `REPO_ROOT`、`tests/TestFiles/Integration/Projects/prepare-dlls.sh` 的 `ROOT`、`PackageIntegrationTest/run_tests.sh` 的 `PROJECT_ROOT` 上溯层数不足，默认路径找不到仓库根的 `apps/Old8Lang.App` 与 `libs/*`。`tests/TestFiles/Integration/Projects/README.md` 仍指向旧路径 `TestFiles/TestProjects/prepare-dlls.sh`。
  - **待办**：三处根目录分别改为相对脚本的 `../../..`、`../../../..`、`../../../../..`，并同步 README 用法。

## 第六批发现（2026-12-12）

- [x] **`catch (e)` 绑定值的可观察形状三模式不一致**
  - **来源**：核查泛型约束错误能否被语言层捕获（T044）时的顺带观察。
  - **现象**：`try { ... } catch (e) { PrintLine(e.Message) }`：IL 抛出的是结构化异常，但 `catch` 绑定的包装对象没有可读的 `Message` 成员；解释器绑定 `ErrorLangValue` 且 `PrintLine(e)` 不输出 `ToString()` 文本；VM 绑定错误对象可读消息。错误码本身一致。
  - **待办**：裁决 `catch` 绑定值的语言层契约（成员、`ToString`、类型名）并三端对齐。
  - **处置（2026-12-13 批次 17）**：契约定为「原值 + 语言错误对象」：默认绑定抛出原值；语言错误对象的 `Message` 为裸消息、`ErrorCode` 为码、`ToStr()`/`PrintLine` 输出裸消息、`typeof` 为语言错误类型名。三模式 `errval`/`ex5_msg` 一致。见 test.md §8.40。

## 批次 16 探针顺带发现（2026-12-13）

- [x] **锁定变量未知成员的报错类型名与位置因模式而异**
  - **来源**：批次 16 `p9c.old8`（`Lock("abc").NoSuchMember`）复核。
  - **现象**：错误码已统一为 `ATTRIBUTE_ERROR`，但类型名不同——解释器说 `StringLangValue`，IL/VM 说 `LockedVariable`；IL 位置仍为 `0:0`，解释器 `1:11`、VM `2:6`。
  - **待办**：统一消息里的接收者类型名口径（内部值还是包装器）并补齐 IL 位置。
  - **处置（2026-12-13 批次 21）**：类型名统一按内部值的语言类型（`VMReflectionHelper.DescribeValueType` / `TypeToString()`），IL 成员访问把 `LangId` 的行列与文件名传入运行期，缺省回落到 `IlExecutionLocationTracker`。探针 `l <- Lock("abc"); z <- l.NoSuchMember` 三模式 `ATTRIBUTE_ERROR 类型 'String' 没有属性 'NoSuchMember'` 且行号 2；回归 `ErrorSurfaceCrossModeBatchTests`。

- [x] **原生转换失败的消息形态因模式而异**
  - **来源**：批次 16 `p10d_type.old8`（模块桥接传入无法转换的字符串）复核。
  - **现象**：IL 抛 `[CAST_ERROR] The input string 'abc' was not in a correct format.`；解释器与 VM 只输出宿主消息 `The input string 'abc' was not in a correct format.`，没有语言错误码前缀。
  - **待办**：统一走 `HostExceptionBridge`/语言错误包装，三模式均带 `CAST_ERROR`（或对齐后的错误码）。
  - **处置（2026-12-13 批次 21）**：`FuncLangValue` 的模块桥接参数转换改走 `ConvertArgument`，`FormatException` 在桥接边界翻译为 `CastError`；`import Math; Math.Factorial("abc")` 三模式均为 `CAST_ERROR`、同一消息且带调用点行号。原生方法内部格式失败仍按 `ARGUMENT_ERROR`。回归 `ErrorSurfaceCrossModeBatchTests`。

## 批次 17 探针顺带发现（2026-12-13）

- [x] **类型化 catch 仅解释器可用**
  - **来源**：批次 17 `ex7_extra.old8`（`catch (ZeroDivisionError e)`）。
  - **现象**：`-f` 正常捕获并输出 `typed:ZERO_DIVISION_ERROR`；`-il`/`-vm` 不按错误类型匹配，异常原样抛出（VM 报未捕获的 `[ZERO_DIVISION_ERROR] 除零错误`）。仅解释器后端测试使用该形态，语法文档未记载。
  - **待办**：裁决类型化 catch 是否为正式语言特性；若是，IL/VM 按错误类型匹配，否则解析期统一拒绝。
  - **处置（2026-12-13 批次 24）**：裁决为正式特性。IL `ExceptionHelper.IsMatch` 先把 CLR 除零归一为语言 `ZeroDivisionError`，再按类型名与继承链匹配（`catch (RuntimeError e)` 可命中）；VM `CheckCustomType` 对 `Old8Exception`（含 `ErrorLangValue` 包装）按继承链匹配。`catch (Exception e)` 仍兜底，CLR 名 `DivideByZeroException` 不匹配语言错误。回归 `TypedCatchCrossModeTests`（5 例，含继承、多 catch 顺序、外层重抛与非错误值），语法文档将同步类型化 catch 写法。

- [x] **普通缺失方法的错误码解释器与 IL/VM 不一致**
  - **来源**：批次 17 `il_missing_call.old8`（`c.missing()`，`c` 为普通类实例）。
  - **现象**：`-f` 报 `ATTRIBUTE_ERROR:类型 'C' 没有属性 'missing'`；IL 编译期、VM 运行期均为 `METHOD_NOT_FOUND_ERROR:类 'C' 中未找到方法 'missing'`。
  - **待办**：统一缺失方法调用的错误码（接口缺失实现已按 `METHOD_NOT_FOUND_ERROR` 收口，解释器普通成员路径仍走 `ATTRIBUTE_ERROR`）。
  - **处置（2026-12-13 批次 21）**：契约定为「调用形态的缺失成员 → `METHOD_NOT_FOUND_ERROR`，非调用属性访问 → `ATTRIBUTE_ERROR`」。解释器类实例方法调用路径改抛 `MethodNotFoundError`；`c.missing()` 三模式统一 `METHOD_NOT_FOUND_ERROR:类 'C' 中未找到方法 'missing'`，`z <- c.missing` 仍为 `ATTRIBUTE_ERROR`。回归 `ErrorSurfaceCrossModeBatchTests`。

- [x] **显式泛型类型实参 `<list>` 三模式解析/求值分歧**
  - **来源**：批次 17 `generic_ok.old8`（`id2<list>(l)`）。
  - **现象**：前三行 `<int>`/`<double>`/`<string>` 三模式正常；`<list>` 行 `-f` 报「不支持字符串与 TypeLangValue 的比较」、IL 编译期 `INVALID_OPERATION_ERROR`、VM `NAME_ERROR 名称 'id2' 未定义`。
  - **待办**：确认显式类型实参是否支持 `list`/`array`/`dict` 等容器名，三模式统一接受或解析期拒绝。
  - **处置（2026-12-13 批次 24）**：裁决为支持。解析启发式 `IsBuiltInTypeName` 补 `any/list/array/dict/dictionary/tuple/function/error/type/task`，`id2<list>(l)` 按泛型调用解析；`<array>`/`<dict>`/嵌套 `<list>` 三模式一致。回归 `ExplicitGenericOverloadResolutionTests` 新增跨模式用例（共 8 例，含 `i < list.Count()` 比较误判回归）。
- [x] **泛型类静态方法的调用形态跨模式不一致**
  - **来源**：批次 25 修复「解释器不支持泛型类体内 `Counter<T>.count`」时实测（2026-12-13）。
  - **现象**：`Counter<int>.bump()` 在 `-f`/`-il` 可执行，VM 报 `METHOD_NOT_FOUND_ERROR`；`Counter.bump()` 仅 `-f` 可执行，`-il` 编译期 `CompilerException`、VM 报 `METHOD_NOT_FOUND_ERROR`。类体内 `Counter<T>.count` 的静态读写与实例方法路径已三模式一致。
  - **待办**：统一泛型类静态方法在显式类型实参与类原名两种调用形态下的三模式行为。
  - **处置（2026-12-13 批次 26）**：裁决为「`Counter<int>.bump()` 与类原名 `Counter.bump()` 都可用；类原名按全部类型参数取 `object` 的默认特化作静态接收者，不做实参推断，静态存储与显式特化共享外壳字段」。根因有两处：① 原探针与测试把函数声明写成 `public static function bump()`，而 `function` 不是关键字，带修饰符时被 ClassParser 当成未初始化静态字段、`bump` 退化为实例方法，显式形态因此只在解释器/IL 偶然可用；改用文档语法 `static func` 后显式形态三模式一致。② IL 的裸类名此前没有静态方法解析入口，`DotOperatorILHelper.TryResolveDefaultGenericSpecialization` 经 `GenericClassSpecializer.CreateSpecialization` 解析默认 object 特化并按「命名实参 → 精确签名 → 默认值」发射静态调用；约束（如 `T : struct`）不接受 object 时抛可读 `CompilerException` 并要求显式类型实参。VM 的裸类名沿用默认特化，无代码改动。探针（`/tmp/gs/bare_func.old8`、`explicit_func.old8`）三模式逐行一致（`1 2 2 2 3 3 10 11 11`、`1 2 3 3`）；回归 `GenericStaticMemberCrossModeTests`（3 例）与 `GenericClassRetainedTests`（6 例），`--filter "FullyQualifiedName~Generic"` 105/105 通过。见 batch26.md §1。

- [x] **`public static function f()` 中的 `function` 被解析成静态字段，方法退化为实例方法**
  - **来源**：批次 26 修泛型类静态方法调用形态时实测。
  - **现象**：`function` 不是关键字（EBNF 只有 `func` 或省略），带修饰符时 `ClassParser` 的「带修饰符的未初始化字段」分支把 `function` 当字段名，随后 `f(...)` 按省略 `func` 的形式解析为**实例**方法；`-f` 因静态成员兜底仍可调用，IL 报「变量未声明」、VM 报 `METHOD_NOT_FOUND_ERROR`。`PrintLine(C.function)` 可读到 `null` 证实伪字段存在。实例方法场景（`public function poke()`）三模式只是碰巧可用。
  - **待办**：解析期拒绝该形态（或把 `function` 收敛为 `func` 别名），并补语法/三模式回归。
  - **处置（2026-12-13 批次 31）**：裁决为解析期直接拒绝——`ClassParser` 在类成员位置检测到标识符 `function` 后跟标识符即抛 `SYNTAX_ERROR`「类成员声明不支持 'function'，请改用 'func'」，不再落入伪字段分支。探针 `/tmp/b31/fn_keyword.old8` 三模式均在同一条语法错误处中止。回归：Parser `ParserErrorTests.Parser_ClassMemberWithFunctionKeyword_ThrowsSyntaxError`（3 例）、Backends `FunctionKeywordMemberRejectedTests`（4 种修饰符组合 + 合法 `func` 声明三模式可运行）；语料 `tests/TestFiles/Parser/Syntax/class_member_function_keyword_error.old8`。`GenericStaticMemberCrossModeTests` 里误用的 `public function poke()` 一并改为 `public func poke()`（该用例原本依赖的伪解析路径已被关闭）。

- [x] **裸类名静态调用给 `T` 形参传实参时解释器/VM 未按 object 接受**
  - **来源**：批次 26 修泛型类静态方法调用形态时实测。
  - **现象**：`class Box<T> { static func put(v:T) -> object { ... } }` 的 `Box.put(5)` 在 `-il` 按默认 object 特化返回 5，`-f`/`-vm` 报 `TYPE_ERROR 期望 T，但得到 int`；无参数形态 `Counter.bump()` 三模式一致。`T : struct` 且签名不含 `T` 的裸类名调用（`Num.bump()`）在 `-f`/`-vm` 得 `1 2 2`，`-il` 因默认 object 特化不满足约束在编译期拒绝并要求显式类型实参（与裁决一致）。
  - **待办**：解释器与 VM 的裸类名静态调用按 `T → object` 绑定形参类型，并对不接受 object 的约束给出同口径可读错误。
  - **处置（2026-12-13 批次 32）**：解释器 `TypeTemplate.CallStaticMethod` 在泛型类原名模板上执行静态方法前绑定类型映射——显式调用用 `TypeArgumentMapping`，裸类名用「全部类型参数 → object」并逐条跑 `GenericConstraintValidator`，约束拒绝时报与 IL 同口径的 `TypeError`；映射写入临时管理器的 `CurrentFunctionTypeArgumentMapping`，`FuncLangValue` 的参数校验随即按 `object` 接受实参。VM 把显式 `Box<int>.静态方法` 与裸类名 `Box.静态方法` 都路由到特化类元数据（`Box$int` / `Box$object`，`EnsureSpecializedClass` 统一生成入口），静态存储仍与外壳共享。探针 `/tmp/b32/` 三模式逐行一致：`box_put2` → `5 7 x`、`static_field` → `1 2 2 2`、`ret_t` → `3 s`；`Num.bump()` 三模式均拒绝并提示写显式类型实参，`Num<int>.bump()` 三模式为 `1`。回归 `GenericStaticMemberCrossModeTests` 新增 3 例（7/7 通过）。见 batch32.md、test.md §8.67。

- [x] **解释器 `ATTRIBUTE_ERROR` 消息泄漏内部类型名 `StringLangValue`**
  - **来源**：批次 17 `ex6_strmsg.old8`（`throw "boom"` 后 `e.Message`）。
  - **现象**：错误码已统一 `ATTRIBUTE_ERROR`；消息中解释器为「类型 'StringLangValue' 没有属性 'Message'」，IL/VM 为「类型 'String' 没有属性 'Message'」。
  - **待办**：解释器错误消息改用语言类型名，与 `typeof()` 口径一致。
  - **处置（2026-12-13 批次 21）**：`LangValueType.Dot` 与 `Instance.Dot` 的缺失成员错误改用 `TypeToString()` 并取成员访问处位置；`x <- "boom"; x.Message` 解释器/VM 均为「类型 'String' 没有属性 'Message'」，IL 类型名同为 `String`。回归 `AttributeErrorTypeNameTests`（覆盖 String/Int/Bool 与缺失方法）。IL 错误码已在批次 22 统一为 `ATTRIBUTE_ERROR`。

- [x] **IL 的 `spawn(obj.method, args...)` 带额外实参不支持**
  - **来源**：批次 17 `spawn_args.old8`（`spawn(c.work, 5)`）。
  - **现象**：`-f`/`-vm` 得 `15`；IL 编译期报「类型 C 没有属性 work」（批次 22 起错误码为 `ATTRIBUTE_ERROR`）。无额外实参的 `spawn(c.work)` 三模式可用。
  - **待办**：为合成 lambda 的形参按目标方法形参类型标注（或改为运行期动态调用），再放开 IL 的额外实参路径。
  - **处置（2026-12-13 批次 24）**：`SpawnFunction` 的 IL 路径改传 `parameters.Skip(1)` 与按 `TypeInferenceVisitor` 推导的形参注解，合成 lambda 形参取目标方法实参类型后再动态调用。回归 `SpawnTests.Spawn_BoundMethodWithExtraArguments_ProducesSameResultInAllModes`（三模式均 `15`）。

## 批次 21 探针顺带发现（2026-12-13）

- [x] **IL：泛型 void 函数调用生成无效 IL（`a56fdd82` 引入）**
  - **来源**：批次 21 显式泛型探针 `/tmp/ovl_g.old8`（`func process<T>(value:T) { PrintLine(...) }; process(42)`）。
  - **现象**：`-il` 报 `IL001 … CLR在创建委托时检测到无效IL代码`，`-f`/`-vm` 正常；`a56fdd82` 起存在，`7a31a185` 正常。
  - **处置（2026-12-13 批次 21）**：类型推断的泛型分支原样返回 `System.Void`，而发射端在调用点压 `VoidLangValue`，语句丢弃不 `pop` 导致求值栈失衡。`GenericMethodSpecializer.ResolveSpecializedReturnType` 统一特化签名，推断把 `void` 映射为 `VoidLangValue`。探针三模式 `generic: 42`，`GenericVoidFunctionIlTests` 通过。

- [x] **解释器 `ListLangValue` 缺少 `Length()`（IL/VM 原生提供）**
  - **来源**：批次 21 扩展方法优先级探针 `/tmp/b21len.old8` 与 `/tmp/b21extprec.old8`。
  - **现象**：无扩展时 `values <- {1, 2, 3}; values.Length()` 在 `-f` 报 `ATTRIBUTE_ERROR 类型 'ListLangValue' 没有属性 'Length'`，`-il`/`-vm` 输出 `3`；声明 `extension list { func Length() -> int { return 999 } }` 后，`-f` 命中扩展输出 `999`，IL/VM 仍命中原生输出 `3`。
  - **处置（2026-12-13 批次 22）**：`LangListCountMethod` 的 `Names` 补齐 `Length`/`length`（`Count` 与 `Length` 同为长度口径），列表与数组三模式均输出 `3`/`4`；扩展同名方法随之按「原生优先」回落。
  - **证据**：`/tmp/b22len.old8` 三模式 `3,4,3`；`ErrorSurfaceCrossModeBatchTests.CollectionLengthAlias_CallableAcrossModes` 通过。

- [x] **IL 缺失属性的错误码与解释器/VM 不一致（`INVALID_OPERATION_ERROR` vs `ATTRIBUTE_ERROR`）**
  - **来源**：批次 21 错误表面探针 `/tmp/b22attr.old8`（`x <- "boom"; x.Message`）。
  - **现象**：类型名已统一为 `String`，但 `-il` 编译期报 `INVALID_OPERATION_ERROR`，`-f`/`-vm` 为 `ATTRIBUTE_ERROR`。IL 的这一路径早于本批存在，与「属性访问报 `ATTRIBUTE_ERROR`」的契约不符。
  - **处置（2026-12-13 批次 22）**：`DotOperatorILHelper.GenerateFieldOrPropertyAccess` 的缺失成员改抛 `AttributeError`（位置取成员访问处，类型名走 `VMReflectionHelper.DescribeTypeName`），与枚举缺失成员的 `NameError` 先例一致；`SYN-OP-007-E1/E2` 的 IL 覆写同步改为 `ATTRIBUTE_ERROR`。
  - **证据**：`/tmp/b22attr2.old8`、`/tmp/b22attr3.old8` 三模式均为 `ATTRIBUTE_ERROR`（`String`/`User`），IL 位置 `2:13`/`10:8`；`ErrorSurfaceCrossModeBatchTests` 5 例与 `OperatorsConformanceTests` 57 例通过。

## 批次 22 探针顺带发现（2026-12-13）

- [x] **字典缺失键的点访问错误码因模式而异（解释器 `KEY_ERROR` vs IL/VM `ATTRIBUTE_ERROR`）**
  - **来源**：批次 22 错误表面探针 `/tmp/b22dictattr.old8`（`d <- {"k": 1}; z <- d.nope`）。
  - **现象**：`-f` 报 `KEY_ERROR 键 'nope' 不存在`；`-il`/`-vm` 报 `ATTRIBUTE_ERROR 类型 'Dictionary' 没有属性 'nope'`。
  - **处置（2026-12-13 批次 22）**：裁决为键访问（与解释器 `DictionaryLangValue.Dot` 一致）。IL 的 `GenerateFieldOrPropertyAccess` 新增原生字典分支（`Count`/`Length` 走 CLR 属性，`Keys`/`Values` 物化为 `List<object>`，其余按字符串键取值，缺失抛 `KeyError`）；VM 的 GetField 同样按 `IDictionary` 分派；`TypeInferenceVisitor` 的字典成员推断与发射端对齐（`Keys`/`Values` → `List<object>`，其余键 → `object`），保证 `d.Keys.Join(...)` 可解析。
  - **证据**：`/tmp/b22dict3.old8`（`d.a`/`Count`/`Length`/`Keys.Join`/`Values.Join`）三模式均为 `1,2,2,a,b,1,2`；`/tmp/b22dict4.old8`（`d.nope`）三模式均为 `KEY_ERROR 键 'nope' 不存在`；`CollectionSemanticsCrossModeTests` 7 例通过。

- [x] **私有成员访问的错误码因模式而异（解释器/IL `ATTRIBUTE_ERROR` vs VM `ACCESS_VIOLATION_ERROR`）**
  - **来源**：批次 22 全量 Conformance 复跑（`SYN-OOP-001-E2`）。
  - **现象**：`private code:int` 后 `s.code`：`-f` 与 `-il`（编译期）报 `ATTRIBUTE_ERROR 类型 'Secret' 没有属性 'code'`；`-vm` 报 `ACCESS_VIOLATION_ERROR 无法访问类 'Secret' 的 private 成员 'code'`。
  - **处置（2026-12-13 批次 22）**：裁决统一为 `ACCESS_VIOLATION_ERROR`，区分「存在但不可访问」与「不存在」。解释器 `AnyLangValue` 的字段/方法/函数值字段权限检查改抛 `AccessViolationError`（按修饰符给 private/protected）；IL 在公开查找落空后再查非公开字段，命中 CLR `Private`/`Family` 时编译期抛同码错误。
  - **证据**：`/tmp/b22priv.old8` 三模式均为 `ACCESS_VIOLATION_ERROR 无法访问类 'Secret' 的 private 成员 'code'`；`ErrorSurfaceCrossModeBatchTests` 6 例与 `ClassesConformanceTests` 44 例通过；`SYN-OOP-001-E2` 三模式期望同步为 `ACCESS_VIOLATION_ERROR`（IL 仍为编译期）。

## 批次 30 探针顺带发现（2026-12-13）

- [x] **解释器：显式 `this.method()` 调用后调用方字段的局部值回退**
  - **来源**：批次 30 探针 `/tmp/b30m/m3.old8`（`x <- 1`；`func inc() -> void { x <- x + 1 }`；`func run() { this.inc(); PrintLine(...) }`）。
  - **现象**：`-f` 输出 `after=1/final=1`，`-il`/`-vm` 为 `after=2/final=2`。被调方法内字段已加 1，但 `run` 结束时 `SyncFieldsFromExecutionScope` 用调用方的旧局部 `x` 覆盖了写回值。批次 30 已让裸调用（隐式 this）改在调用方作用域执行以避开该路径；显式 `this.` 调用仍走嵌套 `ExecuteMethod`，属独立遗留。
  - **处置（2026-12-13 批次 34）**：`AnyLangValue.CallMethod` 在接收者正是调用方 `this`、且实现是普通 `FuncLangValue` 时，与批次 30 裸调用路径一致，直接在调用方作用域运行方法体，字段写回走调用方同一帧；非本类接收者仍走嵌套 `ExecuteMethod`。
  - **证据**：`/tmp/b34/{this_field,this_return,this_recursive}.old8` 修复前解释器 `1/1`、`36/0`、`3`，修复后三模式均为 `2/2`、`36/6`、`3`；新增 `ExplicitThisMethodCallCrossModeTests` 3 例，与风险回归合计 25/25 通过；test.md §8.69。

## 批次 31 探针顺带发现（2026-12-13）

- [x] **IL/VM 内置实例方法的多余实参报错口径不一致**
  - **来源**：批次 31 修 Todo 863 的邻近探针 `/tmp/b31/tostring_x.old8`、`/tmp/b31/equals_extra.old8`。
  - **现象**：`i.ToString("X")`：`-f` 已统一为 `ARGUMENT_ERROR`；`-il` 泄漏宿主 `NULL_REFERENCE_ERROR`（Object reference not set…）；`-vm` 输出 `2A`（反射命中 CLR `ToString(string)`，属合法格式化重载）。`i.Equals(42, 1)`：`-f` 为 `ARGUMENT_ERROR`，`-il` 静默输出 `false`（多余实参被忽略），`-vm` 抛裸 `Parameter count mismatch.`（无语言错误码）。
  - **待办**：为内置实例方法建立统一的「按形参元数绑定」契约：IL 不应把多余实参打成宿主 NRE，VM 应把反射 `TargetParameterCountException` 桥接为语言级 `ARGUMENT_ERROR`；`ToString` 是否开放 CLR 格式化重载需单独立裁决。
  - **处置（2026-12-13 批次 37）**：契约定为「按语言侧声明形参表绑定，不因 CLR 同名重载放宽」。IL 在 `DotOperatorILHelper` 的静态/实例路径与反射回落前，按 `InstanceMethodRegistry` 声明最大元数（`params` 视为无限）与同名 CLR 重载最大形参数校验，超出抛语言级 `ArgumentError`；VM 在原生实例方法分派与 CLR 重载回落处同口径校验，并把 `TargetParameterCountException` 兜底桥接为 `ArgumentError`。注册表新增 public `TryGetDeclaredMaxArgumentCount`。
  - **证据**：`/tmp/b31/tostring_x.old8` 三模式均 `ARGUMENT_ERROR 方法 'ToString' 期望最多 0 个参数，实际提供了 1 个`；`/tmp/b31/equals_extra.old8` 三模式均 `ARGUMENT_ERROR 方法 'Equals' 期望最多 1 个参数，实际提供了 2 个`；`/tmp/b37/legal2.old8` 三模式 `42/hello/HELLO WORLD/4/11` 不变。新增 `BuiltinInstanceMethodArityCrossModeTests` 3 例（取代原先仅断言解释器的同名用例）；test.md §8.72。

- [x] **类体内裸静态方法名（VM）跨模式不一致**
  - **来源**：批次 31 修 Todo 1975 时验证合法 `func` 声明，探针 `/tmp/b31/static_self.old8`、`/tmp/b31/static_self_explicit.old8`。
  - **现象**：`class A { static func f()…; func poke() { return A.f() + 1 } }`：`-f`/`-vm` 输出 `8`，`-il` 编译期 `NotSupportedException`（`TryEmitUserStaticMethodCall` 在 `TypeBuilder` 未 `CreateType` 前调用 `GetMethods`）。`poke()` 里写裸名 `f()`：`-f`/`-il` 输出 `8`，`-vm` 报 `NAME_ERROR 名称 'f' 未定义`。类外 `A.f()` 三模式均正常。
  - **处置（2026-12-13 批次 33）**：显式 `A.f()`（IL）已随 `TryEmitUserStaticMethodCall` 的 `TypeBuilder` 守卫修复，三模式均输出 `8`；仅剩 VM 在实例方法作用域内的裸静态方法名回落未实现。
  - **处置（2026-12-13 批次 35）**：VM 在 `ExecuteCallInstruction` 两处 `NameError` 前新增 `TryInvokeEnclosingClassStaticMethod`：从帧函数名 `类名.方法名` 取类名前缀，经 `TryResolveClassByName` 后按名查 `StaticMethods`，命名实参先 `ArrangeArgumentsWithNamed`，随后与显式路径同样校验并 `CallFunction`；调用点在类体内，private 静态方法可见。
  - **证据**：`/tmp/b31/static_self.old8` 修复前 `-vm` NAME_ERROR，修复后 `8/8/8`；新增 `BareStaticNameCrossModeTests` 3 例（public、private、带实参），与静态成员回归合计 16/16 通过；test.md §8.70。

## 批次 35 探针顺带发现（2026-12-13）

- [x] **静态方法体内的裸静态方法名（解释器）跨模式不一致**
  - **来源**：批次 35 验证 VM 裸名回落时的邻近探针 `/tmp/b35/static_static.old8`（`static func f(); static func g() { return f() + 1 }`）。
  - **现象**：`-il`/`-vm` 输出 `8`，`-f` 报 `NAME_ERROR 名称 'f' 未定义`。解释器静态方法在隔离管理器执行，只注入静态变量、不注入同类静态方法绑定。
  - **处置（2026-12-13 批次 36）**：解释器 `TypeTemplate.CallStaticMethod` 改为先压独立帧，再在同一帧 `SetLocal` 注入同类静态方法与静态变量（参数临时绑定也进同帧），`finally` 统一弹帧；方法体内裸名经 `VisitInstance` 回退命中局部绑定后按函数值调用。
  - **证据**：`/tmp/b35/static_static.old8` 三模式 `8/8/8`；新增 `StaticBareNameNamedArgsCrossModeTests.BareStaticName_InStaticMethod_MatchesAcrossModes` 与带位置实参用例，三模式逐行一致；test.md §8.71。

- [x] **IL 类体内裸静态方法名的命名实参调用**
  - **来源**：批次 35 探针 `/tmp/b35/named.old8`（`add(a: 2, b: 3)`，`add` 为同类静态方法）。
  - **现象**：`-f`/`-vm` 输出 `6`，`-il` 报 `NAME_ERROR 名称 'add' 未定义`；位置实参版本 `-il` 正常。
  - **处置（2026-12-13 批次 36）**：`CompilerVisitor.VisitInstance` 的命名实参分支在全局函数回落之后、解释器桥接之前，按 `InClassEnv` 的 `TypeBuilder` 解析同类方法并复用 `this.method(命名实参)` 的发射（`TryEmitBuildingClassMethodCall` 按形参名重排）；`TypeInferenceVisitor.VisitInstance` 同步解析该形态的返回类型，避免调用点按 `object` 做转换生成无效 IL。
  - **证据**：`/tmp/b36/named.old8` 修复前 `-il` NAME_ERROR（补发射后曾出现 InvalidProgram），修复后三模式 `6/6/6`；`StaticBareNameNamedArgsCrossModeTests.BareStaticName_WithNamedArguments_MatchesAcrossModes` 通过；test.md §8.71。

## 批次 33 探针顺带发现（2026-12-13）

- [x] **解释器函数/静态方法可见调用者局部变量（动态作用域）**
  - **来源**：批次 33 验证静态方法隔离性，探针 `/tmp/b33/isolation.old8`、`/tmp/b33/dyn.old8`。
  - **现象**：`func f() { return y }` 由 `func g() { y <- 5; return f() }` 调用时，`-f` 输出 `5`（解析到调用者局部 `y`），`-il` 编译期报未定义、`-vm` 运行期 `NAME_ERROR`；静态方法 `S.f()` 同样如此。解释器按调用者作用域执行未捕获闭包的具名函数，形成动态作用域。
  - **待办**：明确函数/静态方法体的名字解析契约（词法 vs 动态作用域）并与 IL/VM 对齐；属独立语义裁决，不在静态链式调用修复范围内。
  - **处置（2026-12-13 批次 48 裁决）**：契约定为词法作用域——函数体只解析声明处可见的名字，调用者局部不可见。顶层具名函数记录 `DeclaringManager`，执行时由其 `NewGlobalScopeManager()` 派生帧（共享全局帧、不继承调用者帧）；defer/全局写回行为保持不变。探针 `/tmp/b48p/dyn.old8` 修复前 `-f` 输出 `5`，修复后 `-f`/`-vm` 均 `NAME_ERROR 名称 'y' 未定义`，`-il` 编译期拒绝（IL 需完整类型注解）。回归 `LexicalScopeCrossModeTests`（调用者局部不可见、全局可见、闭包写回 `11/8`、静态方法隔离）。

## 批次 36 探针顺带发现（2026-12-13）

- [x] **VM 实例方法体内裸名实例方法的命名实参调用**
  - **来源**：批次 36 修复 IL 类体裸名命名实参时的邻近探针 `/tmp/b36/inst_named.old8`（`func compute() -> int { x <- mul(a: 2, b: 3); return x + 1 }`）。
  - **现象**：`-f`/`-il` 输出 `7`，`-vm` 报 `NAME_ERROR 名称 'mul' 未定义`；同形的裸名位置实参（`mul(2, 3)`）与显式 `this.mul(a: 2, b: 3)` 在 `-vm` 均正常，缺口仅在「裸名 + 命名实参」的实例方法回落。
  - **待办**：VM `ExecuteCallInstruction` 在类环境内对裸名命名实参调用补同类实例方法解析（可参照批次 35 的 `TryInvokeEnclosingClassStaticMethod`，但需按 `this` 接收者发 `callvirt`）。
  - **处置（2026-12-13 批次 37）**：`BytecodeVisitor.Values` 的隐式 this 分支（`LoadThis + CallMethod`）去掉 `namedCount == 0` 限制：命名值紧跟位置实参压栈，`CallMethod` 操作数携带命名参数名数组，运行期按形参名重排并校验元数。位置实参与显式 `this.method(...)` 路径保持原状。
  - **证据**：`/tmp/b36/inst_named.old8` 修复前 `-vm` NAME_ERROR，修复后三模式 `7/7/7`；新增 `BareInstanceNamedArgsCrossModeTests` 7 例（裸名命名实参、混排、逆序、private、父类继承、子类重写、静态回落防回归）；test.md §8.72。

## 批次 38 探针顺带发现（2026-12-13）

- [x] **值的 `GetType().Name` 三模式返回宿主类型名**
  - **来源**：批次 38 复核 union 分支探针 `/tmp/b38/union_gettype.old8`（`func show(v:int|string|bool) -> string { return v.GetType().Name }`）。
  - **现象**：`-f` 返回 `IntLangValue`/`StringLangValue`/`BoolLangValue`，`-il`/`-vm` 返回 `Int32`/`String`/`Boolean`。`.GetType()` 是作为 CLR 实例方法暴露的宿主反射，两种模式各自暴露宿主类型，均与语言类型名（`Int`/`String`/`Bool`）不对应。
  - **待办**：裁决 `.GetType()` 的契约——改为返回语言类型值（与 `TypeOf` 一致，`.Name` 给语言名）或在文档登记为宿主反射限制；改动需同步 MODE_SUPPORT 与 API_REFERENCE。
  - **处置（2026-12-13 批次 40）**：裁决为语言语义——`GetType()` 返回与 `TypeOf` 等价的类型值，`TypeLangValue` 增加 `Name`（同 `Value`）。解释器、IL、VM 三路径统一：无参 `GetType()` 在 IL 发射 `ReflectionHelper.TypeOf`，动态接收者与 null 同口径；用户类显式声明同名方法时保留用户实现。基本类型、联合形参、集合、用户类实例均返回 `Int`/`String`/`Bool`/类名。回归 `GetTypeNameCrossModeTests` 4 例，见 batch40.md §2、test.md §8.75。

## 批次 39 验证顺带发现（2026-12-13）

- [x] **Debug 构建下解释器 `sumDown(100)` 递归触发 RECURSION_ERROR**
  - **来源**：合入 VM tuple 返回注解修复后，在 master 上跑 `CircularReferenceTests`（Debug）。
  - **现象**：`RecursionDepth_WithinLimit_ExecutesSuccessfully`（`sumDown(100)`）在 `-c Debug` 报 `RECURSION_ERROR 最大递归深度为 200`，同一测试在 `-c Release` 通过；`VariateManager.MaxRecursionDepth=200` 且 `TryEnsureSufficientExecutionStack()` 在 Debug 加大的解释器调用栈上更早失败。与本次改动的 VM 校验无关，属既有的构建配置敏感问题。
  - **待办**：评估按构建配置放宽深度上限或降低单次语言调用的托管栈占用；在此之前该用例只在 Release 档稳定。
  - **处置（2026-12-13 批次 41）**：裁决为「语言上限 200 与 `RecursionError` 契约不变，栈探测保留」——放宽栈保护会把语言级错误变成不可捕获的 `StackOverflowException`。测试侧改用 `RunWithLargeStack`（8 MB 显式栈线程 + `ExceptionDispatchInfo` 回抛），Debug 下 `CircularReferenceTests` 8/8、Release 8/8；`VariateManager` 补注释说明可达深度依赖宿主栈与构建配置。见 batch41-test.md。

- [x] **`Round2PerformanceSmokeTests` 的 250 ms 时间上限在机器高负载下会误报**
  - **来源**：批次 39 全量门禁（`20261213T024719Z-20fc0eed`）在四个并发 Agent 编译/测试期间运行，`EscapingClosureCreateAndCall_StaysWithinAllocationBudget(vm: True)` 失败；随后隔离复跑三次均为 10 ms / 1,600,000 B，Backends 全量复跑通过（该用例 222 ms，接近 250 ms 上限）。
  - **现象**：分配量阈值（7.25 MB）远未触及，失败来自 `ms < 250` 的时间断言；CPU 被并发构建占满时真实耗时显著放大。
  - **待办**：评估把时间上限放宽或改为可配置（如按 `Stopwatch` 的 CPU 时间而非墙钟），并在高负载机器上避免把该用例当门禁硬失败；在此之前全量门禁应在无并发构建时运行。
  - **处置（2026-12-13 批次 41）**：`Round2PerformanceSmokeTests` 时间上限调整为 `TimeLimitMs = 2_000`（实测 10~222 ms 的 9~200 倍余量），分配量断言保持硬阈值不变；并发四代理构建期间连跑 3 次全部通过。粗阈值用例仍保留 `PerformanceSmoke` 分档随默认档运行。见 batch41-test.md。

## 批次 40 验证顺带发现（2026-12-13）

- [x] **实例方法内不写类名访问静态字段（裸名）三模式不一致**
  - **来源**：批次 40 修复 mixin 静态成员时，继任代理用 `/tmp` 探针发现；普通类同样复现。
  - **现象**：`static count:int <- 0` 后在实例方法里执行 `count <- count + 1`：`-f` 把静态成员按值复制到方法作用域，写入落到局部（`1/1/0`）；`-il`/`-vm` 为 `1/2/2`。裸名读取在 `-f`/`-il` 可用，`-vm` 报 `NAME_ERROR`。限定名 `M.count` / `M.bump()` 三模式一致。
  - **待办**：统一解释器对静态成员的绑定（裸名读写应解析回类型级存储，而不是复制值）；修复后把 mixin 静态成员回归扩展到裸名形态，并同步 MODE_SUPPORT。
  - **处置（2026-12-13 批次 41）**：解释器实例方法注入静态字段改为「注入类型级当前值 + 函数出口写回」，不再每次调用重新求值初值；形参同名时按 IL/VM 惯例遮蔽、不注入不回写。常规类三模式 `1/2/2`，形参遮蔽 `3/7`。回归 `StaticFieldBareNameCrossModeTests` 3 例，见 `batch41-scope.md`。**mixin 静态字段的裸名形态仍未对齐**（`-f` `1/2/2`、`-il` `1/2/0`、`-vm` `NAME_ERROR`），另记下方「批次 42 探针顺带发现」。

## 批次 41 探针顺带发现（2026-12-13）

- [x] **接口带泛型实参作 `is`/`as` 目标三模式均未实现**
  - **来源**：批次 41 接口泛型修复时发现（`batch41-iface.md` §5）。
  - **现象**：`b is Container<int>`（类写 `implements Container`）：`-f`/`-il` 为 false（解释器按类名精确比对，特化名不匹配），`-vm` 在 `BytecodeVisitor.Expressions.Operation` 直接抛异常。语法可解析，三模式均未实现泛型接口实参判定。
  - **待办**：裁决语法契约（是否允许带实参接口作 `is` 目标、实参是否参与判定），再统一三模式；VM 至少要给出可捕获错误而不是未处理异常。
  - **处置（2026-12-13 批次 44）**：裁决为「只按接口基名判定，实参不参与」；解释器识别 `GenericInstanceExpression` 接口目标、IL 走 `IlInterfaceRegistry`、VM 消除裸异常（非接口泛型目标 `is` 恒 false / `as` 恒 null）。回归 `InterfaceGenericArgumentTargetCrossModeTests`，见 `batch44-ifaceargs.md`。

- [x] **VM 泛型特化类的父类元数据丢失（`parentClassName = null`）**
  - **来源**：批次 41 接口泛型修复时发现（`batch41-iface.md` §5）。
  - **现象**：VM `GenerateSpecializedClass` 以 `parentClassName = null` 声明特化类，`class Derived<T> extends Base` 的特化不继承 `Base` 的成员表；本批只补了接口与 mixin 名。
  - **待办**：核实 IL/解释器对特化类父链的处理，VM 补父类名与成员查找。
  - **处置（2026-12-13 批次 42）**：`GenerateSpecializedClass` 新增 `ResolveSpecializedParentClassName`——父类非泛型直接沿用；父类泛型按类型映射替换实参、复用 `Base$int` 命名并预先登记父类特化；实参不匹配/自继承回退原行为。回归 `GenericInheritanceParentChainCrossModeTests` 3 例（非泛型父类方法/字段、泛型父类方法、覆盖方法），见 `batch42-vmgen.md`。遗留见下方「批次 42 探针顺带发现」。

- [x] **`tests/Catalog/known-defects.json` 的 `conformanceEntries` 旧指纹未清理**
  - **来源**：批次 41 严格档计数调查（本文件「808 行」条目的调查记录）。
  - **现象**：`run=null`、`IL001`、`预期语言错误，但实际执行成功` 三类旧指纹会让 `conformance_report.py` 确定性报 `RecoveredNeedsReview`；增量失败已由 `50d494c8` 修复，当前严格档实际只剩 3 条构造性 `KnownDefectLink` 失败。
  - **待办**：人工确认后清理/重签这些 `conformanceEntries`，与恢复覆盖（E7）一并处理。
  - **处置（2026-12-13 批次 47）**：`conformanceEntries` 已为空，`conformance_report.py` 对本轮 TRX 返回 EXIT=0（无 `RecoveredNeedsReview`）；`entries` 仅剩 win32 平台项 `DEF-WIN-EXTERN-LONG-IL`，`skippedEntries` 3 条为不可捕获栈溢出用例。

- [x] **IL/VM 类型表达式 `GetType("User")` 求值失败**
  - **来源**：批次 41 扩展库宿主专用入口裁决（`batch41-libs.md` §遗留 2）。
  - **现象**：`GetType("User")` 在 `-f` 可执行（交给宿主是字符串），`-il`/`-vm` 在语言层先报「类型表达式求值失败」。
  - **待办**：裁决带字符串参数的类型表达式在 IL/VM 的支持面，或统一报可捕获的语言错误。
  - **处置（2026-12-13 批次 43）**：核查确认直接 `GetType("X")` 三模式本就一致（返回类型值）；真实触发点是类型值作模块/静态类桥接实参时被二次求值。解释器对值形态 `TypeLangValue` 直接返回；IL 改走 `GetTypeChecked(object)` 桥接、VM 非字符串实参改为可捕获 `INVALID_OPERATION_ERROR`。回归 `GetTypeByNameCrossModeTests` 4 例，见 `batch43-gettype.md`。

- [x] **`tests/Catalog/api-catalog.json` 扩展库条目状态未刷新**
  - **来源**：批次 41 扩展库修复（`batch41-libs.md` §遗留 3）。
  - **现象**：API-MOD-260..272 仍标 `MappedKnownDefect`，API-MOD-274..283/293..304 仍标 `MappedUnexecuted`；本批已修复对应缺陷但未同步 mappedCases。
  - **待办**：随 E7 恢复覆盖时一并更新目录状态。
  - **处置（2026-12-13 批次 47）**：逐项核对 36 个入口均为 `Mapped` 且 `mappedCases` 非空（260–272、274–283、293–304），不再有 `MappedKnownDefect`/`MappedUnexecuted` 残留；场景清单重生成后 `uncoveredScenarios` 为 0。

- [x] **IL 同名模块顶层变量共享全局槽位**
  - **来源**：批次 41 IL 模块函数读取本模块变量修复（`batch41-mod.md` §遗留）。
  - **现象**：同一裸名变量被两个模块函数引用时共享全局槽位，`a.readOwn()` 可能读到后导入模块的值；别名直接访问 `a.payload` 仍正确。
  - **待办**：彻底隔离需按模块改名槽位，改动面较大，留待专项。
  - **处置（2026-12-13 批次 44）**：`GlobalVariableScope.ActiveModuleVariables` 按模块路径哈希改名槽位（`__o8module_<hash>_...`），导入内联、缓存命中、嵌套导入统一换名；导入方裸名提升保持既有「后导入覆盖」。探针三模式 `1/100/3/100`，回归 `ModuleTopLevelVariableCrossModeTests` 新增 3 例，见 `batch44-modvars.md`。

- [x] **VM 模块函数写回模块顶层变量不持久**
  - **来源**：批次 41 IL 模块顶层变量修复（`batch41-mod.md` §遗留）。
  - **现象**：模块函数内写回模块顶层变量后，VM 输出 `1,2,1`，解释器/IL 为 `1,2,2`（运行时当前值语义）。
  - **待办**：对齐 VM 的模块变量存储与写回。
  - **处置（2026-12-13 批次 44）**：`LoadedModule` 惰性 `Environment` 由全部导出函数闭包与变量导出共享，`StoreGlobal` 落到同一 `UpValueCell`。探针三模式 `1/2/3`，回归同上。

- [x] **IL 缺失导入符号只能编译期抛 `ImportError`**
  - **来源**：批次 41 IL 模块顶层变量修复（`batch41-mod.md` §遗留）。
  - **现象**：错误码与解释器/VM 的 `IMPORT_ERROR` 一致，但发生在编译期，语言层 `try/catch` 无法捕获。
  - **待办**：评估编译期导入错误与运行期可捕获错误的边界，必要时改为运行期检查。
  - **处置（2026-12-13 批次 47 裁决）**：保留编译期检查（静态模块链接的既有设计），不改为运行期；错误码与消息已与解释器/VM 对齐，作为阶段差异登记在 `Docs/MODE_SUPPORT.md` 第 54 条与 `changes/Todo.md` 批次 47 裁决条目。

## 批次 42 探针顺带发现（2026-12-13）

- [x] **mixin 静态字段裸名三模式不一致**
  - **来源**：批次 41 修常规类裸名静态字段时用 `/tmp/b42/mixin_bare.old8` 复测。
  - **现象**：`mixin MC { static count }`、`class MA with MC { func inc() { count <- count + 1 } }`：`-f` `1/2/2`、`-il` `1/2/0`（裸名写入不落 mixin 类级存储，`MC.count` 仍为 0）、`-vm` `NAME_ERROR`。
  - **待办**：IL/VM 的类内标识符解析需把 mixin 静态字段纳入类作用域（或统一裁决裸名不可见、要求限定名，并让解释器同样报错）。
  - **处置（2026-12-13 批次 44）**：IL `MergeMixinMembers` 不再复制 mixin 静态字段，裸名重定向到声明 mixin 的类级存储；VM `GetStaticFieldOwner` 沿本类 → mixin 优先级链（含父 mixin）查找，`DeclareMixin` 先登记外壳再编译方法体。探针三模式 `1/2/2`，回归 `MixinStaticFieldBareNameCrossModeTests`，见 `batch44-mixinstatic.md`。

- [x] **VM 方法体内裸名读父类实例字段报 `NAME_ERROR`**
  - **来源**：批次 42 VM 泛型父链修复的邻近探针（`batch42-vmgen.md` §遗留 1）。
  - **现象**：`class B extends A { func readX() { return x } }`（`x` 定义在 `A`）在 `-vm` 编译期 `NAME_ERROR`；`-f`/`-il` 正常，运行期 `GetField` 本身能沿链解析。普通类与泛型类均复现。
  - **待办**：`BytecodeCompiler.IsClassField` 沿 `BaseClassName` 上溯；注意与静态字段继承语义一起裁决。
  - **处置（2026-12-13 批次 43）**：`IsClassField` 改为本类字段直查 → 父类链实例字段（带防环，复用特化类名）→ 本类静态字段；读写均可。mixin 方法编译用不登记类表的合成上下文，仍走本类直查。回归 `InheritedFieldBareNameCrossModeTests` 4 例，见 `batch43-vmfield.md`。静态字段仍不沿父链（另行裁决）。

- [x] **IL 父类方法内裸调被覆盖方法按静态绑定**
  - **来源**：批次 42 VM 泛型父链探针（`batch42-vmgen.md` §遗留 2）。
  - **现象**：`d.callHello()`（`callHello` 定义在父类、裸调 `hello()`，子类覆盖 `hello`）：`-f`/`-vm` 输出 `derived`，`-il` 输出 `base`。Todo 1598 条目只覆盖了子类方法体内裸调。
  - **待办**：IL 类方法内裸名实例方法调用按运行期接收者分派（与批次 30 的解析顺序契约一致）。
  - **处置（2026-12-13 批次 43）**：复查确认非泛型子类已正确，真因在泛型特化类：`GenericClassSpecializer` 的实例方法只标 `Public`，同签名方法不占父类虚表槽位。统一改为 `Public | Virtual | HideBySig`（不带 `NewSlot`），与普通类一致。回归 `ParentMethodImplicitOverrideDispatchCrossModeTests` 6 例，见 `batch43-vmdispatch.md`。

- [x] **泛型父类字段在子类特化下的校验与初值**
  - **来源**：批次 42 VM 泛型父链探针（`batch42-vmgen.md` §遗留 3）。
  - **现象**：父类字段类型参数为 `E`、子类特化 `Derived<T>` 时，解释器把父类字段挂到子类名下按未替换的 `E` 校验报错；IL 同场景父类字段初值丢失（输出 0）；VM 修复后为正确值。
  - **待办**：解释器特化时替换父类字段注解；IL 在特化类初始化中补父类字段初值。
  - **处置（2026-12-13 批次 44）**：解释器 `BuildMethodTableAndFieldTable` 按本类映射与 `extends` 实参替换父类字段注解、方法映射同源；IL `GenerateConstructor` 编译模板字段初值为 `Stfld`。探针 `-f`/`-il` 均 `3/3/3`，回归 `GenericInheritanceFieldAndInitCrossModeTests`，见 `batch44-inherit.md`。

- [x] **解释器 `super.init()` 调到无 `init` 的父类静默通过**
  - **来源**：批次 42 VM 泛型父链探针（`batch42-vmgen.md` §遗留 4）。
  - **现象**：`-f` 静默通过，`-il`/`-vm` 报 `METHOD_NOT_FOUND init`。
  - **待办**：解释器 `super` 调用找不到目标方法时报 `METHOD_NOT_FOUND_ERROR`。
  - **处置（2026-12-13 批次 43）**：`SuperProxy` 的 `CallParentConstructor`/`CallParentMethod` 在父链方法表缺失时改抛可捕获 `MethodNotFoundError`（错误码 `METHOD_NOT_FOUND_ERROR`），不再返回 null 或报 `ATTRIBUTE_ERROR`。回归 `SuperMissingTargetCrossModeTests` 5 例，见 `batch43-super.md`。IL 仍为编译期 `INVALID_OPERATION_ERROR`（阶段差异）。

- [x] **Backends 与 Conformance 并行运行时偶发共享临时目录干扰**
  - **来源**：批次 42 DapperRow 修复的并行测试（`batch42-dapper.md` §测试）。
  - **现象**：两项目并行跑时 Conformance 曾现 1 条失败，单独复跑 996/996 通过；疑似共享临时目录/文件。
  - **待办**：排查测试基类的临时目录命名（按进程/用例隔离），或在门禁中保持项目串行。
  - **处置（2026-12-13 批次 43）**：模块导入测试的按类名子目录仍跨进程共用根 `old8lang-module-tests`，`BytecodeFileTests` 用固定文件名。新增 `TemporaryDirectory.ProcessScopedRoot` 按进程号隔离根目录，字节码文件改 GUID 命名。定向 8 例通过，提交 `2c60128a`。

## 批次 43 探针顺带发现（2026-12-13）

- [x] **IL `super` 缺失目标为编译期 `INVALID_OPERATION_ERROR`**
  - **来源**：批次 43 解释器 super 修复（`batch43-super.md` §遗留）。
  - **现象**：`super.init()`/`super.nope()` 缺目标时 `-f`/`-vm` 为运行期可捕获 `METHOD_NOT_FOUND_ERROR`，`-il` 在编译期报 `INVALID_OPERATION_ERROR`（消息一致）。
  - **待办**：裁决 IL 是否改为运行期检查；若保留阶段差异，在 MODE_SUPPORT 已知限制中登记。
  - **处置（2026-12-13 批次 45）**：裁决为运行期可捕获。IL 找不到父类目标签名时不再编译期抛错，改为发射 `IlTypeErrors.ThrowMethodNotFound` 桩（类名 + 方法名 + 调用点行列），三模式均 `METHOD_NOT_FOUND_ERROR` 且错误码/消息一致。回归 `SuperMissingTargetCrossModeTests` 6 例，见 `batch45-super.md`。

- [x] **直接父类无 `init`、祖类有 `init` 时跨模式行为未验证**
  - **来源**：批次 43 解释器 super 修复（`batch43-super.md` §遗留）。
  - **现象**：解释器会调用祖类 `init`；VM 是否同样未验证（继承模型未改）。
  - **待办**：补三模式探针后统一；若应为 `METHOD_NOT_FOUND_ERROR` 需同时调整解释器查找语义。
  - **处置（2026-12-13 批次 44 复测）**：`A.init`、`B extends A`、`C extends B` 实例化三模式均 `1`，无需改动。

- [x] **VM 泛型特化子类不执行继承来的 `init`**
  - **来源**：批次 43 VM 父类字段修复（`batch43-vmfield.md` §遗留 2）。
  - **现象**：特化子类字段读写已通，但实例化时不运行继承的 `init`，字段保持 null。
  - **待办**：VM 特化类实例化补父类构造链。
  - **处置（2026-12-13 批次 44）**：`SelectInheritedInitMethod` 沿类层级（含 `Base$int` 特化名）找最近可接受 `init`，对象构造与无参构造共用；泛型特化表达式构造同样沿 `BaseClassName` 查。探针修复前 `5/5/0`、修复后 `5/5/5`，回归 `GenericInheritanceFieldAndInitCrossModeTests`，见 `batch44-inherit.md`。

- [x] **VM 父类方法体内带实参裸调报 `NAME_ERROR`**
  - **来源**：批次 43 IL 分派修复（`batch43-vmdispatch.md` §遗留 1）。
  - **现象**：无参裸调已按运行期接收者分派；带实参的裸调在 VM 仍 `NAME_ERROR`（`-f`/`-il` 正常）。
  - **待办**：VM 编译器带实参方法调用解析补同层覆盖。
  - **处置（2026-12-13 批次 44 复测）**：`class B extends A { func h() { return g(41) } }` 三模式均 `42`，已不复现，无需改动。

- [x] **非泛型子类直接 `extends` 泛型父类特化（`class C extends B<int>`）三模式不完整**
  - **来源**：批次 43 VM 父类字段与 IL 分派修复（`batch43-vmfield.md` §遗留 1、`batch43-vmdispatch.md` §遗留 2）。
  - **现象**：IL/VM 报 `METHOD_NOT_FOUND`，VM 父类名 `Box<int>` 未映射到特化名；解释器类型参数未替换。
  - **待办**：三模式统一「显式特化父类名」解析，或语法层拒绝该形态并给可捕获错误。
  - **处置（2026-12-13 批次 44）**：裁决为解析期拒绝（提示让子类声明类型参数），三模式统一 `SYNTAX_ERROR`；`class C<T> extends Box` 省略实参改为按位置绑定子类类型参数（三模式 `3`）。回归 `GenericInheritanceBindingParserTests` 与 `GenericInheritanceFieldAndInitCrossModeTests`，见 `batch44-inherit.md`。裸父类形态（`class IntBox extends Box`）另记条目。

- [x] **静态字段裸名不沿父类链继承**
  - **来源**：批次 43 VM 父类字段修复（显式保留本类静态字段判定，`batch43-vmfield.md`）。
  - **现象**：实例字段裸名已沿父链；静态字段裸名仍只认本类，跨模式语义未裁决。
  - **待办**：与 mixin 静态字段裸名（上节条目）一起裁决「裸名可见性 + 限定名要求」。
  - **处置（2026-12-13 批次 45）**：裁决为「静态字段只有声明类一份存储」。解释器 `TypeTemplate.EnumerateStaticMembersAlongChain` 按当前类→父类注入（每层先自身、再 mixin，含父 mixin）并在出口写回声明类；IL `DefineFields` 登记祖先字段、裸名静态走 `ldsfld/stsfld`（不再压 `ldarg.0`）；VM 编译期 `GetStaticFieldOwner` 与运行期 `FindStaticFieldOwnerInHierarchy` 都沿父链解析。三模式 `5/6/6/6/6`、`1/2/2/2`、跨类遮蔽 `100/110/…/110` 一致；回归 `InheritedStaticFieldCrossModeTests` 5 例，见 `batch45-static.md`。

## 批次 44 探针顺带发现（2026-12-13）

- [x] **非泛型子类继承裸泛型父类（`class IntBox extends Box`）三模式不一致**
  - **来源**：批次 44 泛型继承解析期契约（`batch44-inherit.md` §遗留）。
  - **现象**：`class Box<T> { val:T <- 3 }`、`class IntBox extends Box`：`-f` 输出 `3`，`-il`/`-vm` 报 `ATTRIBUTE_ERROR 类型 'IntBox' 没有属性 'val'`。语法层无法判定父类是否泛型（父类声明可在后），因此未与 `extends Box<int>` 一起在解析期拒绝。
  - **待办**：裁决裸父类形态（要求实参、要求子类保留类型参数，或运行期按未绑定类型参数处理），再统一三模式。
  - **处置（2026-12-13 批次 45）**：裁决为「未写出的类型参数按动态类型（`object`）处理」——IL 继承父类 `Box_Object` 特化、VM `BaseClassName` 指向 `Box$object`、解释器把父类 `T` 替换为 `object`；约束不接受 `object`（如 `where T: struct`）时三模式统一 `TYPE_ERROR` 并提示保留类型参数。回归 `BareGenericParentInheritanceCrossModeTests` 7 例，见 `batch45-baregen.md`。

## 批次 45 探针顺带发现（2026-12-13）

- [x] **`super` 目标存在但实参不匹配的 IL 错误码**
  - **来源**：`batch45-super.md` §6.1。
  - **现象**：`class A { func init(x:int) }` + `super.init()` 时 `-f`/`-vm` 为运行期 `ARGUMENT_ERROR`，IL 因找不到匹配签名报 `METHOD_NOT_FOUND_ERROR`。
  - **待办**：对齐「方法存在但重载不匹配」与「方法不存在」的错误码分类。
  - **处置（2026-12-13 批次 46）**：裁决为「名字存在但签名不匹配 → `ARGUMENT_ERROR`，名字完全缺席 → `METHOD_NOT_FOUND_ERROR`」。IL `GenerateSuperInstanceMethodCall` 区分两种情形，后者仍发 `IlTypeErrors.ThrowMethodNotFound` 桩，前者发新 `ThrowParameterMismatchAt`（运行期可捕获 `ArgumentError`，消息带调用点行列）；VM `CallSuperMethod` 在调用前用 `ValidateSuperArguments` 统一口径，实参元数不符抛 `ArgumentError`。回归 `SuperMissingTargetCrossModeTests` 新增 `ParentInitArgumentCountMismatch_*`、`ParentInitTooManyArguments_*` 两例，11/11 通过。

- [x] **无父类类里的 `super` 错误码三模式不一致**
  - **来源**：`batch45-super.md` §6.2。
  - **现象**：IL 报运行期 `METHOD_NOT_FOUND_ERROR 类 'LangObject' 中未找到方法`；`-f` 为 `INVALID_OPERATION_ERROR 当前类没有父类`；`-vm` 为 `TYPE_ERROR 类 Standalone 没有父类`。
  - **待办**：统一该形态的错误码（批次 45 只把它从编译期改为运行期可捕获）。
  - **处置（2026-12-13 批次 46）**：裁决为 `INVALID_OPERATION_ERROR`，消息统一 `类 'X' 没有父类`，`X` 取 `super` 的解析起点类（方法声明类）而非最派生实例类。解释器 `SuperProxy` 新增 `CreateNoParentClassError()`（`ResolveCurrentClassName()` 先取 `CurrentExecutingClassName` 再退回实例元数据）；IL 改发新 `IlTypeErrors.ThrowNoParentClass` 桩；VM `CallSuperMethod` 抛 `InvalidOperationError`。回归 `SuperWithoutParent_ReportsInvalidOperationInAllModes`、`SuperWithoutParent_Uncaught_StopsScriptAtRuntimeInAllModes`。

- [x] **`super.父类名(...)` 构造调用 IL/VM 不支持**
  - **来源**：`batch45-super.md` §6.3。
  - **现象**：`-f` 支持 `super.Person(name)` 映射到父类 `init`；IL/VM 只查字面名为 `Person` 的方法，报 `METHOD_NOT_FOUND_ERROR`。
  - **待办**：三模式统一构造调用映射或在语法层限定。
  - **处置（2026-12-13 批次 46）**：按解释器既有语义统一——`super.init(...)` 与 `super.父类名(...)` 都先查父类 `init`，该名字完全缺席时才退回「与父类同名」的旧式构造方法。IL `GenerateSuperInstanceMethodCall` 与 VM `CallSuperMethod` 的 `lookupNames` 同步为 `["init", 父类名]`。回归 `SuperWithParentClassName_MapsToParentConstructorInAllModes`。

- [x] **类声明前向引用时 IL/VM 丢父链**
  - **来源**：`batch45-baregen.md` §5.1。
  - **现象**：`class IntBox extends Box` 写在 `class Box` 之前：`-f` 正常，IL「变量 'val' 未声明」/ VM `NAME_ERROR`；非泛型父类同样。
  - **待办**：IL/VM 类表改为两阶段构建（先登记全部类名再解析父链）。
  - **处置（2026-12-13 批次 47）**：IL 先 `RegisterForwardClassDeclarations` 登记全部声明，编译子类时用 `MaterializeForwardParentClass` 物化父类，重入用节点身份防环；VM 的 `BytecodeCompiler.PreprocessClassDefinitions` 三轮收集类名/父链/方法体后再统一登记。普通父类、泛型父类、三层链、泛型子类继承前向父类的三模式输出一致；互相继承在 IL/VM 报可捕获 `TYPE_ERROR`（解释器栈溢出另记条目）。回归 IL `ForwardClassDeclarationCrossModeTests` 5 例、VM 同名类 8 例。

- [x] **VM 经子类名调用继承的静态方法报 `METHOD_NOT_FOUND_ERROR`**
  - **来源**：`batch45-baregen.md` §5.2。
  - **待办**：VM 静态方法查找沿 `BaseClassName` 上溯（与静态字段一致）。
  - **处置（2026-12-13 批次 46）**：VM 新增 `FindStaticMethodInHierarchy`，沿 `BaseClassName` 逐层查找并返回声明类元数据；裸名静态回落与静态分派都改走它，最近层声明优先（子类重声明同名静态方法遮蔽父类，且命中后不再上溯）。探针三模式 `5/5/5`、`3/3/3`；回归 `InheritedStaticMethodAndGenericStaticFieldCrossModeTests` 7/7。

- [x] **VM 泛型类静态方法体内裸名写静态字段报 `NAME_ERROR`**
  - **来源**：`batch45-baregen.md` §5.3。
  - **现象**：`class Holder<T> { static count; static func bump() { count <- count + 1 } }` 在 `-vm` 报 `NAME_ERROR 名称 'count' 未定义`；普通类正常。
  - **待办**：泛型特化外壳的静态字段裸名解析与普通类对齐。
  - **处置（2026-12-13 批次 46）**：`BytecodeCompiler` 新增 `ResolveGenericStaticShellName`，泛型特化静态字段的属主回退到未特化静态外壳（`Holder$int` → `Holder`），静态存储与外壳共享。探针 `bump` 三模式 `1/2/2`；回归同上（`GenericStaticMethod_BareStaticFieldReadWrite_AllModes`、`GenericInstanceMethod_BareStaticFieldReadWrite_AllModes`）。

- [x] **IL 约束错误文本用 CLR 类型名**
  - **来源**：`batch45-baregen.md` §5.4。
  - **现象**：非泛型子类继承泛型父类的约束拒绝，`-il` 文本为 `Object`，解释器/VM 为 `object`。
  - **待办**：类型名展示统一走语言层名称。
  - **处置（2026-12-13 批次 46）**：`GenericConstraintValidator` 的 `*WithDotNetType` 四条错误消息改走 `ToLanguageTypeName`（`object`/`int`/`double`/`string`/`bool`/`char` 用语言写法）；`CompilerVisitor.ToLanguageTypeName` 补 `object` 映射。探针三模式均报 `'object'`；回归 `BareGenericParentInheritanceCrossModeTests` 增断言消息含 `'object'`、不含 `'Object'`，7/7 通过。

- [x] **`Task.WhenAny` 含无结果任务的 `.Result` 三模式不一致**
  - **来源**：`batch45-taskstatic.md` §7.1；一致性目录保留 `API-STC-003`。
  - **现象**：`Task.WhenAny([Task.Delay(1)]).Result.ToStr()` 为 `-f` 空串 / `-il` `null` / `-vm` 空串。
  - **待办**：`.Result` 路径复用 `.Await()` 的 `VoidLangValue` 保留语义。
  - **处置（2026-12-13 批次 46）**：IL `RuntimeWhenAny` 对无结果任务返回 `VoidLangValue.Instance`（与 `.Await()` 一致），`.Result` 桥接层按空串投影。探针三模式 `whenany=[]`；回归 `TaskFactoryValueCrossModeTests.WhenAnyWithoutResultTask_ResultIsVoidAcrossModes`，一致性用例 `API-STC-003` 转正。

- [x] **裸 `Task.Factory` 值对象三模式建模不一致**
  - **来源**：`batch45-taskstatic.md` §7.2。
  - **现象**：`f <- Task.Factory; f.ToStr()` 为 `-f` `ATTRIBUTE_ERROR`、`-il` `NativeObject(...TaskFactory)`、`-vm` `TaskFactory`。
  - **待办**：统一静态属性值对象是否可当作语言值。
  - **处置（2026-12-13 批次 46）**：裁决为语言值。`TaskFactoryClassLangValue` 作为 `Task.Factory` 的值形态，`ToStr()` 为 `TaskFactory`，支持 `StartNew`；IL 在 `Task.Factory` 取值处生成该值对象，未知成员回落 `ThrowMethodNotFound` 桩；类型推断把 `Task.Factory` 推为 `TaskFactoryClassLangValue`、工厂 `StartNew` 推为 `Task<object>`。探针三模式 `factory=TaskFactory value=5 run=METHOD_NOT_FOUND_ERROR`；回归 `BareTaskFactory_IsPrintableLanguageValueAcrossModes`、`FactoryValueStartNew_WorksAcrossModes`、`FactoryValueMissingMember_ReportsMethodNotFoundAcrossModes`。

- [x] **`Task.Factory.StartNew` 第二实参类型校验不齐**
  - **来源**：`batch45-taskstatic.md` §7.3、§7.4。
  - **现象**：解释器/VM 要求第二实参是 `TaskScheduler`，IL 求值后忽略任意类型；`StaticClassNamedArguments` 表中该方法的第二形参名仍写作 `cancellationToken`。
  - **待办**：值语义与类型错误路径对齐后再改共享命名表。
  - **处置（2026-12-13 批次 46）**：IL 在 `StartNew` 调用点插入 `EmitTaskSchedulerArgumentCheck`/`EnsureTaskSchedulerArgument`，第二实参不是 `TaskScheduler` 时抛运行期 `TYPE_ERROR`（消息经 `DescribeValueType` 写语言类型名，如 `期望 TaskScheduler，但得到 Int`）；共享命名表 `["Task.Factory.StartNew"]` 第二形参改名为 `scheduler`，VM 值对象分派按新表重排命名实参。探针三模式 `bad=TYPE_ERROR`；回归 `StartNew_NonSchedulerSecondArgument_ReportsTypeErrorAcrossModes`、`StartNew_WithSchedulerArgument_WorksAcrossModes` 与一致性用例 `TASK018`–`TASK020`。


- [x] 2026-12-13 布局检查：三个后端目录的 g7_string_forin.old8 与资源索引哈希不一致，核对语料后刷新索引并复跑 check_layout.py。
  - **处置（2026-12-13 批次 46）**：三份语料内容一致（同 MD5），索引停留在 `8216ad7c` 之前；运行 `tests/Tools/refresh_resource_index.py`（1064 文件 / 1026 条目 / 新增 7）后 `check_layout.py` 通过。

## 批次 46 探针顺带发现（2026-12-13）

- [x] **`TaskAPI_TaskWithCancellation_HandlesTaskCancellation` 时序竞态导致门禁偶发失败**
  - **来源**：批次 46 全量门禁 runId `20261213T054511Z-31b75432`（Backends 未登记失败 1 例），断言 `Expected "cancelled" / Actual "completed"`。
  - **现象**：用例 `Task.Run` 内循环 1000 次并在每次检查 `token.IsCancellationRequested`，主线程随即 `cts.Cancel()`；并发负载下任务可能在取消生效前跑完，返回 `"completed"`。单测重复 8/8 通过，属负载敏感的既有时序竞态，与批次 46 改动无关。
  - **处置（2026-12-13 批次 47）**：任务体改为先 `gate.Task.Wait()` 阻塞，主线程 `cts.Cancel()` 后再 `gate.SetResult(0)` 放行；任务要么在启动前被取消，要么放行后必见 `IsCancellationRequested`，断言保持 `cancelled` 不变。连续 10 次过滤运行全部通过。

- [x] **解释器继承来的父类静态方法体读不到父类静态字段（裸名）**
  - **来源**：批次 46 修 VM 泛型静态字段时的邻近探针 `/tmp/b46/generic_parent_static.old8`。
  - **现象**：`class Base { static tag; static func label() { return tag } }` + `class Holder<T> extends Base { static func callLabel() { return label() } }`，`Holder<int>.callLabel()` 为 `-il`/`-vm` 输出 `b`，`-f` 报 `NAME_ERROR 名称 'tag' 未定义`。解释器在调用者类（Holder）的隔离帧里执行父类静态方法，只注入 Holder 的静态成员。
  - **待办**：静态方法帧按「方法声明类」注入静态成员，而不是按接收者类。
  - **处置（2026-12-13 批次 47）**：`FuncLangValue` 增加 `StaticDeclaringClassName`（泛型实例化与函数值化时一并复制），执行帧优先按声明类注入静态成员、找不到再退回接收者类；`super.field <- v` 也补了 `SuperProxy.SetParentMember` 同口径判定。回归 `InheritedStaticMethodAndGenericStaticFieldCrossModeTests.InheritedStaticMethodBody_ReadWriteParentStaticField_AllModes`（`5/6/6` 三模式一致）。

- [x] **无父类类里 `super.字段` 三模式结果不同**
  - **来源**：批次 46 修 `super` 错误码时的邻近探针 `/tmp/b46/superfield.old8`（`class A { val: int <- 1; func f() { return super.val } }`）。
  - **现象**：`-f` 报 `INVALID_OPERATION_ERROR`；`-il` 报 `ATTRIBUTE_ERROR 类型 'LangObject' 没有属性 'val'`；`-vm` 输出 `1`（落到本类字段）。方法调用的无父类错误已在批次 46 统一，字段形态未覆盖。
  - **待办**：IL/VM 的 `super.字段` 与 `super.方法()` 一样先判父类存在，错误码与消息对齐解释器。
  - **处置（2026-12-13 批次 47）**：IL/VM 的 `super.字段` 读写先判父类存在，三模式统一 `INVALID_OPERATION_ERROR` + `类 'X' 没有父类`；解释器补 `SuperProxy.SetParentMember` 覆盖写形态。回归 `SuperMissingTargetCrossModeTests.SuperFieldWithoutParent_ReportsInvalidOperationInAllModes`（读、写各一条）。

- [x] **`super.方法(...)` 不支持命名实参**
  - **来源**：批次 46 修 `super` 错误码时的邻近探针 `/tmp/b46/supernamed.old8`（`super.hi(msg: msg)`）。
  - **现象**：`-vm` 输出 `A:x`，`-f`/`-il` 报 `ARGUMENT_ERROR 参数 'msg' 缺少实参`——两后端把命名实参当位置实参校验。
  - **待办**：`super` 调用路径接入 `StaticClassNamedArguments`/命名实参重排（参照各后端普通方法调用）。
  - **处置（2026-12-13 批次 47）**：解释器 `SuperProxy.SelectMethod`/`ExecuteParentMethod` 与 IL 的 super 调用路径接入普通方法的命名实参重排与校验，三模式 `super.hi(y: "w", x: "v")` 均为 `v/w`，缺命名实参均为 `ARGUMENT_ERROR`。回归 `SuperMissingTargetCrossModeTests.SuperMethodNamedArguments_AreReorderedAndValidatedInAllModes`。

## 批次 47 探针顺带发现（2026-12-13）

- [x] **`api-catalog.json` API-MOD-207 的 mappedCases 指向已删除的声明 Fact，conformance gate 直接失败**
  - **来源**：批次 47 跑 `python3 tests/Tools/conformance_report.py` 时输出 `api-catalog.json: API-MOD-207 引用不存在的声明方法: ApiVectorModuleConformanceTests.VectorNNormalize_IsDeclaredUnexecutableNormalizeZeroVector`。
  - **处置（2026-12-13 批次 47）**：删掉已不存在的声明 Fact 引用，把 API-MOD-207 升级为 `Mapped`，由正式用例 `API-MOD-VECN-NORMALIZE-N1` / `API-MOD-VECN-ALIAS-N1` / `API-MOD-VECN-INVALID-N1` 覆盖 normal、别名与非法实参三个维度；boundary 由 zero 向量分支覆盖。场景清单已重生成。

- [x] **探针用例 `API-MOD-VECN-NORMALIZE-PROBE` 写证据但不进 inventory，gate 报「计划与发现不一致」**
  - **来源**：同一批 `conformance_report.py` 运行，证据文件出现该用例的 Interpreter/Il/Vm 三行，但 inventory 与计划中没有它。
  - **处置（2026-12-13 批次 47）**：inline 探针改为向量套件 `Cases` 中的三个正式用例，进入 inventory 与场景清单（`caseIndex`），不再有计划外证据行。

- [x] **解释器选择性导入 `TrainKMeans` 时 `MlModelHandle` 构造解析失败**
  - **来源**：批次 47 刷新 ML catalog 状态时的探针 `/tmp/b47t2/probe_ml_alias.old8`。
  - **现象**：`import { TrainKMeans } from MachineLearning` 后调用 `TrainKMeans(...)`，解释器报 `MlModelHandle` 构造相关错误；改成 `import MachineLearning as ML` 或整模块导入则正常，IL/VM 也正常。
  - **待办**：选择性导入的符号绑定需带上模块内部依赖类型（`MlModelHandle`）的构造信息。
  - **处置（2026-12-13 批次 48）**：选择性导入加载模块自身类型表与内部绑定，不只抽取显式导出符号；`InterpreterVisitor` 对 `NativeAnyLangValue` 返回的宿主对象不再重复包装构造（`InstanceObj` 已存在时直接复用）。探针 `/tmp/b48p/ml/main.old8` 修复前 `-f` 报 `类型 'BoundLoader' 没有匹配 1 个参数的构造函数`，修复后三模式均 `kmeans-ok`。回归 `SelectiveImportInternalTypesCrossModeTests`。

## 批次 47 修复中确认的遗留（2026-12-13）

- [x] **解释器循环继承（`class A extends B` / `class B extends A`）直接栈溢出**
  - **来源**：批次 47 前向类声明回归 `ForwardClassDeclarationCrossModeTests.MutualInheritance_ReportsCatchableLanguageError`。
  - **现象**：IL/VM 已改为编译期可捕获 `TYPE_ERROR`（消息含继承环），解释器在该形态下运行期栈溢出，单元测试无法安全捕获。
  - **待办**：解释器构建类表时同样做祖先环检测，统一报 `TYPE_ERROR`。
  - **处置（2026-12-13 批次 48）**：`TypeTemplate.BuildMethodTableAndFieldTable` 增加继承路径 `HashSet`，进入时登记类名、退出时移除，重复入栈抛 `TypeError`（消息「检测到循环继承：类 'A' 直接或间接继承了自身」），与批次 44 的类型参数替换合并实现；`BuildMetadata` 捕获异常时清空元数据缓存避免脏数据。探针 `/tmp/b48p/cyclic2.old8` 修复前 `-f` `Stack overflow`，修复后 `-f` 报可捕获 `TYPE_ERROR`（`-il` 编译期、`-vm` 运行期同码）。回归 `CyclicInheritanceCrossModeTests`。

- [x] **IL 未注解返回值的泛型方法调用被当作无返回值**
  - **来源**：批次 47 前向声明探针 `/tmp/b47/generic_method.old8`（`Holder<int>().twice()`，泛型方法体 `return 2` 无 `-> int`）。
  - **现象**：`-il` 报「打印参数不能是无返回值的表达式」，即使不涉及前向声明；补 `-> int` 后正常，解释器/VM 无注解也可用。
  - **待办**：泛型方法特化时按方法体推导返回类型，或在缺失注解时按动态 `object` 返回值处理。
  - **处置（2026-12-13 批次 48）**：`GenericClassSpecializer.ResolveMethodReturnType` 与 `GenericMethodSpecializer.ResolveSpecializedReturnType` 在缺 `-> T` 时用临时局部按方法体做类型推断（`FuncLangValue.GetItemType`），推断不出时回退动态 `object`；`TypeInferenceVisitor` 两个调用点同步传入局部管理器。探针 `/tmp/b48p/generic_method.old8` 修复前 `-il` 报「无返回值」，修复后三模式均 `2`。回归 `GenericMethodInferredReturnCrossModeTests`。

- [x] **IL 缺失导入符号保持编译期 `IMPORT_ERROR`（批次 47 裁决）**
  - **裁决**：IL 的静态模块链接保留编译期检查，不改为运行期；错误码与解释器/VM 一致、阶段不同，作为阶段差异登记在 `Docs/MODE_SUPPORT.md` 第 54 条。

- [x] **`conformance_report.py --self-test` 在零 KnownFailure 的运次上无法构造 R-DEFECT-PRECISE 反例**
  - **来源**：批次 47 严格档门禁（runId `20261213T063000Z-b47gate`，零失败）后带 `--self-test` 复核。
  - **现象**：输出 `SELFTEST FAIL R-DEFECT-PRECISE: 证据中没有 KnownFailure，无法构造反例`。`known-defects.json` 现仅剩 win32 平台项 `DEF-WIN-EXTERN-LONG-IL`，macOS/Linux 的全绿运次不产生 KnownFailure 行，自检直接判失败；CI 的 Linux gate 会命中同一路径。
  - **待办**：自检在无 KnownFailure 时用合成行构造反例，或改为对缺陷基线表做变异。与本批修复无关，按硬规则 6 记录，不在批次 47 内改工具。
  - **处置（2026-12-13 批次 48）**：`build_synthetic_defect_snapshot` 在证据没有任何 KnownFailure 行时，于内存副本追加一条独立的合成 KnownFailure 用例与配套缺陷登记（`DEF-SELFTEST-SYNTHETIC`，不写入真实证据、不进入正式计划），并先验证该合成基线本身可被接受，再用它驱动「表现漂移 / 缺陷恢复 / 基线未执行」三条反例；有真实 KnownFailure 时行为不变。证据：本轮 `--self-test` EXIT=0（`R-COVERAGE / R-DEFECT / R-DEFECT-PRECISE / R-EVIDENCE / R-ASSERTION / R-DECLARED / R-STAGE 反例全部检出`），常规校验同样 EXIT=0；见治理方案 `test.md §8.82`。

## 批次 48 探针顺带发现（2026-12-13）

- [x] **IL 嵌套导入链上模块函数读取下层模块变量报「变量未声明」**
  - **来源**：批次 48 工具代理复检 m3 时的探针 `/tmp/b48p/c/main_{nested,nested2,sel,alias}.old8`。
  - **现象**：模块 A 导入模块 B、B 的函数读取 B 自己导入的模块 C 的模块级变量（`base`）时，`-f` 输出 `42`/`41` 等正确值，`-vm` 同值，`-il` 报 `变量 'base' 未声明`（普通、选择性、别名三种导入入口同形）；同模块内「函数后声明变量」与「函数读写本模块变量」在 IL 已正常。
  - **待办**：IL 内联多层模块时把下层模块的模块级变量绑定传播到引用处，补回归。独立于批次 44 已收口的单层形态。
  - **处置（2026-12-13 批次 49）**：`GlobalVariableScope` 增加「本模块 import 进来的变量」映射（`ActiveModuleImports`，按嵌套栈式保存/恢复），模块内联结束时按提供方模块的隔离槽位把变量登记进外层映射并在 `ResolveSlotName` 里解析；`FileModuleExports.VariableSlots` 记录模块可见变量的槽位，缓存命中同样可传播。模块函数体经 `VisitFuncInit` 继承 `ModuleAliases`/`ModuleAliasExports`，`alias.member` 在非顶层作用域改读提供方槽位。探针 `/tmp/b48p/m3n/`：修复前 `main_nested`/`main_nested2`/`main_sel` 的 `-il` 报「变量 'base' 未声明」、`main_alias` 报「变量 'b' 未声明」；修复后 `main_nested`/`main_nested2` 三模式均 `42`/`41`，`main_sel`/`main_alias` 三模式均 `41`。回归 `NestedModuleVariableCrossModeTests`（7 例）。

- [x] **IL 入口程序函数读取导入模块的模块级变量仍报「变量未声明」**
  - **来源**：批次 49 复检嵌套导入时的探针 `/tmp/b49x/main_entryfn.old8`（入口 `import "./b.old8"` 后 `func readBase() -> int { return base }`）。
  - **现象**：`-f` 输出 `41`，`-il` 报 `变量 'base' 未声明`。入口程序没有模块上下文，本次修复只把绑定传播到「模块内 import」，未覆盖入口作用域。
  - **待办**：给入口程序也建立导入变量映射，并按「入口自己的顶层槽位优先、其次导入提升」解析；同时处理入口顶层重新赋值与函数体读取的存储一致性。
  - **处置（2026-12-13 批次 50）**：`GlobalVariableAnalysis.Analyze` 的成功与回退两条路径都给入口作用域初始化 `ActiveModuleImports` 映射，入口导入时 `PropagateModuleVariableSlots` 把提供方隔离槽位登记进来；`ResolveSlotName` 在入口作用域先认「入口自己的裸名槽位」（入口顶层重新赋值写自己的绑定，不污染模块存储），再认导入映射。探针 `/tmp/b49x/main_entryfn.old8` 修复后三模式均 `41`；`/tmp/b50edge/main3.old8`（导入后入口重赋值 7、模块函数回读）三模式均 `41/7/42`。回归 `EntryFunctionModuleVariableCrossModeTests`（2 例）。见 `test.md §8.84`。
  - **残留（另立条目）**：入口函数声明在导入之前、入口先后普通导入两个同名模块变量两种顺序形态仍不一致。

- [x] **IL：入口函数声明在导入之前时，函数体读取导入模块变量报「变量未声明」**
  - **来源**：批次 50 补 2451 回归时的对照探针 `/tmp/b50edge/main4.old8`（`func readEntry() { return base }` 写在 `import "./mod_one.old8"` 之前）。
  - **现象**：`-f`/`-vm` 输出 `41`，`-il` 编译期报 `变量 'base' 未声明`（2451 只覆盖「先导入、后声明函数」的顺序）。
  - **待办**：IL 编译函数体时尚未处理后面的导入语句；需要预扫描入口导入（或延迟函数体编译）再解析导入变量。
  - **处置（2026-12-13 批次 51）**：入口块编译前按源码顺序预扫描排在声明之后的普通/选择性导入，只登记模块变量的隔离槽位与入口导入映射、不内联模块体；别名导入与改名选择性导入按设计跳过（它们不提升裸名）。探针 `/tmp/b50edge/main4.old8` 三模式均 `41`。回归 `EntryFunctionBeforeImportModuleVariableCrossModeTests`（4 例）。见 `test.md §8.85`。

- [x] **IL：入口先后普通导入两个都导出同名模块变量的模块时，后者的初始化写槽报 NAME_ERROR**
  - **来源**：批次 50 补 2451 回归时的边界探针 `/tmp/b50edge/main2.old8`（`mod_a` 与 `mod_b` 都导出 `x`，入口 `import` 两者后读 `x`/`readA()`/`readB()`）。
  - **现象**：`-f`/`-vm` 输出 `20/10/20`；`-il` 在 `mod_b` 的 `x <- 20` 处运行期报 `NAME_ERROR 名称 '__o8module_..._mod_b_old8_x' 未定义`。已用基线版本二分确认该缺陷在批次 50 改动前同样存在，与本批无关。
  - **待办**：核查后导入模块的隔离槽位为何不在运行期全局槽表中（疑似槽位类型初始化与内联后补登记的先后顺序）。
  - **处置（2026-12-13 批次 51）**：根因不是槽位登记顺序，而是模块体内联时 `TryEmitGlobalStore` 以「导入方已有同名裸名局部变量」为由放弃槽位写入（第一个模块 `PromoteModuleVariables` 建立的裸名局部），导致第二个模块的隔离槽位从未赋值，模块函数读取时报未定义。新增 `GlobalVariableScope.IsOwnModuleSlotScoped`，模块顶层读写都优先自己的隔离槽位；`CaptureModuleVariables` 也改为优先取槽位快照（否则会捕获导入方的旧值）。同时 `MergeImportedModuleGlobals` 把模块全部顶层变量提升为隔离槽位，修掉「只有变量没有函数的模块」导入方读不到的问题。探针 `/tmp/b50edge/main2.old8`、`/tmp/b51dup/t2.old8`、`t3.old8`、`/tmp/b51probe/main_v{1,2}.old8` 三模式一致。回归 `MultipleImportedModuleVariablesCrossModeTests`（4 例）。见 `test.md §8.85`。

- [x] **VM 模块函数写入导入的模块变量不与下层模块共享存储**
  - **来源**：批次 49 嵌套导入探针 `/tmp/b49z/main_write.old8`（A 的 `writeBase(10)` 写 B 的 `base`，再读 A 的 `readBase()`/`bumpA()`）。
  - **现象**：`-f` 与 `-il` 输出 `10`/`11`（写回共享绑定），`-vm` 输出 `41`/`42`（写入落在副本上）。本次修复让 IL 与解释器一致，VM 侧差异待裁决。
  - **待办**：按解释器语义统一 VM 的导入变量写入是否回写提供方模块作用域。
  - **处置（2026-12-13 批次 50）**：VM 模块存储改为按模块一份共享 `UpValueCell`（`ModuleGlobals`），导入符号按引用绑定到提供方单元；模块函数写入直接落到提供方存储，模块自己的函数立即读到新值。同时补齐解释器普通导入的写回传播（`ModuleSystemService` 共享模块捕获作用域，此前各函数独立克隆留下重绑前的导入表）。探针 `/tmp/b50wb/main_{plain,alias,sel}.old8` 三模式均 `10`/`11`；入口文件位于其它目录、CWD 不同亦一致。回归 `VMImportedModuleVariableWriteBackCrossModeTests` 3 例（普通/别名/选择性）。

- [x] **入口文件里的相对导入在 `-f`/`-il` 按当前工作目录解析，`-vm` 按入口文件目录解析**
  - **来源**：批次 49 复检探针时顺带发现：在 worktree 根目录执行 `-f/-il /tmp/b48p/m3n/main_alias.old8`，`import "./b"` 被解析成「当前目录/b.old8」并报模块不存在；同一条命令 `-vm` 正常输出 `41`。`cd` 到模块目录后三模式一致。
  - **现象**：解释器与 IL 的入口导入以进程当前目录为基准，VM 以入口文件所在目录（`baseDirectory`）为基准，跨模式不一致。
  - **待办**：统一入口相对导入的基准目录（优先入口文件目录，找不到再回退当前目录），并补跨模式回归。与本次 IL 模块变量绑定无关，按硬规则 6 记录。
  - **处置（2026-12-13 批次 50）**：`ModuleResolver.ResolveLocalFile` 统一为入口/来源目录优先、回退 CWD；IL 入口 `Build(code, path)` 与内联模块 `Build(code, moduleAbsolutePath)` 保留基准目录，并在内联期间同步 `Manager.Path`。从 CWD=/tmp 运行 `/tmp/b50wb/main_{plain,alias,sel}.old8` 三模式均 `10`/`11`。回归 `EntryRelativeImportCrossModeTests` 15 例（入口目录优先、CWD 回退、两者皆缺报错、模块内部嵌套相对导入等）。

- [x] **IL：模块函数体内调用 `别名.成员()` 形式的导入模块函数生成无效程序**
  - **来源**：批次 50 相对导入复检（代理在旧基线报告同类场景 `变量未声明`；批次 50 修好路径解析后暴露为 codegen 问题）。
  - **现象**：`mod_d.old8` 以 `import "./mod_c.old8" as c` 导入，函数体 `return c.inner()`；入口 `d.callInner()` 时 `-f`/`-vm` 输出 `7`，`-il` 运行期报 `RUNTIME_ERROR Common Language Runtime detected an invalid program`。模块变量读写与直接调用在三模式均正常，缺口限于函数体内对别名成员函数的调用代码生成。
  - **待办**：核查 `CompilerVisitor` 生成模块函数体（独立 `DynamicMethod`）时别名成员调用的 IL 栈/签名，补跨模式回归。按硬规则 6 记录，与本批相对导入修复无关。
  - **处置（2026-12-13 批次 51）**：别名成员调用按 `TypeInferenceVisitor` 契约把值类型结果装箱为 `object`（新增 `EmitModuleAliasValueType`），void 调用保持 `VoidLangValue`，修掉导出函数分支与两处回退分支的无效 IL。探针 `/tmp/b50wb/main_nested.old8` 三模式均 `7`。回归 `NestedModuleAliasFunctionCallCrossModeTests`（3 例）。见 `test.md §8.85`。

- [x] **VM mixin 方法体内裸名前向调用（`return name()`，`name` 声明在后）报名称未定义**
  - **来源**：批次 48 前向声明泛型探针顺带发现（IL 代理报告）。
  - **现象**：方法与后声明的同类方法之间以裸名互相调用（含非泛型形态），`-f`/`-il` 正常，`-vm` 报 `NAME_ERROR 名称 'b' 未定义`。
  - **待办**：VM 类体编译期预先登记全部方法的符号，允许裸名前向调用。
  - **处置（2026-12-13 批次 49，V1 收口）**：复检确认普通类方法的前向裸名调用已在批次 47 的「先登记签名再编译方法体」中修复（`class_fwd` 探针三模式 `7`）；残留缺陷只在 mixin 方法体。VM 现在对 mixin 同样先登记全部方法占位元数据、把 mixin 元数据先入表再编译方法体，并让 `IsInstanceMethodInClassChain` 识别 mixin 名、沿 mixin 自身与父 mixin 查找实例方法（运行期按 `this` 实际类型分派）。探针 `/tmp/b49v/mixin_fwd.old8` 修复前 `-vm` 报 `名称 'name' 未定义`，修复后三模式均 `hi o8`。回归 `ForwardBareNameMethodCallCrossModeTests` 6 例（普通类位置/命名/语句/互递归 + mixin 位置/命名）。

## 批次 51 探针顺带发现（2026-12-13）

- [x] **IL：别名导入仍泄漏裸名变量绑定**
  - **来源**：批次 51 复现三模式不一致时的探针 `/tmp/b51res/leak.old8`（`import "./mod.old8" as m` 后直接 `PrintLine(base)`）。
  - **现象**：`-f`/`-vm` 报 `NAME_ERROR 名称 'base' 未定义`，`-il` 输出 `41`；别名导入按契约只绑定别名对象，不应把模块顶层变量提升为裸名。
  - **待办**：别名导入的模块内联不要回填裸名提升（`PromoteModuleVariables` 按导入形态区分），补跨模式回归。按硬规则 6 记录。
  - **处置（2026-12-13 批次 52）**：`VisitImportStatement` 按导入形态分支——别名导入跳过 `PromoteModuleVariables`，槽位传播改为按名字过滤（别名导入传空集，选择性导入只传未改名的列表项），缓存命中路径同口径。探针 `/tmp/b51res/leak.old8` 三模式一致报错（`-il` 编译期「未声明」）；回归 `ModuleAliasBareNameLeakCrossModeTests`（8 例，含选择性导入泄漏）。

- [x] **IL：入口函数声明在别名导入之前、函数体调用 `别名.成员()` 报「变量未声明」**
  - **来源**：批次 51 探针 `/tmp/b51res/fnbefore.old8`（`func f() { return m.bumpB() }` 写在 `import "./mod.old8" as m` 之前）。
  - **现象**：`-f`/`-vm` 输出 `42`，`-il` 编译期报 `变量 'bumpB' 未声明`。批次 51 的入口预扫描按设计跳过别名导入（不提升裸名），未登记别名导出表。
  - **待办**：预扫描别名导入时只登记模块别名→导出快照元数据、不提升裸名，并让函数体里的 `别名.成员()` 能按快照解析。按硬规则 6 记录。
  - **处置（2026-12-13 批次 52）**：入口块改为两阶段编译——先按源码顺序编译全部 `ImportStatement`，再编译块内声明（函数/类声明没有运行期效果，导入之间与声明之间的相对顺序均不变），使声明写在导入之前时别名导出表与普通模块变量都已登记。探针 `/tmp/b51res/fnbefore.old8` 三模式均 `42`；回归 `EntryFunctionBeforeImportModuleVariableCrossModeTests` 新增别名用例（5 例）。

- [x] **IL：别名成员调用作为别名函数实参时输出 `hi System.String`**
  - **来源**：批次 51 探针 `/tmp/b51res/aliasarg.old8`（`import "./mod.old8" as m; PrintLine(m.greet(m.hello()))`）。
  - **现象**：`-f`/`-vm` 输出 `hi ok`，`-il` 输出 `hi System.String`，实参被按委托/类型名求值。
  - **待办**：核查嵌套别名成员调用的求值顺序与栈上传值（外层调用的实参退化为类型名说明内层结果被丢弃或替换），补跨模式回归。按硬规则 6 记录。
  - **处置（2026-12-13 批次 52）**：根因在 `Instance.LoadParameterWithConversion` 的 string 转换分支——对 `object` 接收者用非虚 `Call object.ToString()`，执行的是 `object` 的实现，返回类型名。改为引用类型走 `Callvirt object.ToString()`（虚分派到运行期覆写）、值类型保持直接 `Call`。探针 `/tmp/b51res/aliasarg.old8` 三模式均 `hi ok`；回归 `AliasMemberArgumentConversionCrossModeTests`（1 例，去掉修复时失败）。

## 批次 52 探针顺带发现（2026-12-13）

- [x] **IL：选择性导入把未列出（或改名后的原名）的模块变量提升为裸名**
  - **来源**：批次 52 复检别名裸名泄漏时补测的探针 `/tmp/b52sel/sel_unlisted.old8`（模块导出 `base`/`other`，入口 `import { base } from ...` 后读 `other`）与 `sel_renamed.old8`（`import { base as b }` 后读 `base`）。
  - **现象**：`-f`/`-vm` 均 `NAME_ERROR`；`-il` 分别输出 `7`、`41`。`PromoteModuleVariables` 对选择性导入仍提升模块全部顶层变量，选择性绑定本身只登记列表内的名字。
  - **待办**：把裸名提升与槽位传播（`PromoteModuleVariables`/`PropagateModuleVariableSlots`）限制为普通导入；选择性导入已由 `RegisterVariableAlias` 逐项绑定。补跨模式回归。
  - **处置（2026-12-13 批次 52）**：只有普通导入调用 `PromoteModuleVariables`；`PropagateModuleVariableSlots` 增加 `onlyNames` 过滤，选择性导入只传播未改名的列表项，改名后的原名与列表外名字均不再绑定。探针 `sel_unlisted`/`sel_renamed` 三模式一致报错（`-il` 编译期「未声明」）；列表内与改名绑定仍正常（`selective` 41/hi x、`rename` 41）。回归同 `ModuleAliasBareNameLeakCrossModeTests`。

- [ ] **IL：类方法体内调用 `别名.成员()` 无法解析别名或跨动态模块引用**
  - **来源**：批次 52 修入口函数先于别名导入时补测的类方法探针 `/tmp/b52probe/clsbefore.old8`（类声明在别名导入前）与 `/tmp/b52probe/cls_after.old8`（类声明在导入后）。
  - **现象**：`-f`/`-vm` 输出 `42`；`-il` 两种声明顺序均编译期报 `变量 'm' 未声明`。把别名表补进类作用域（`classLocal`）与类方法局部作用域（`methodLocal`）后，错误变为 CLR `Unable to import a global method or field from a different module`——类方法体生成在类的动态模块里，别名成员调用跨动态模块引用被 CLR 拒绝。
  - **待办**：类方法体里的别名成员调用改为经委托表/`Globals` 间接调用以避开跨模块 MemberRef，或统一类方法的动态模块归属；与模块函数体内的别名调用（批次 51 已修）对照定位。
  - **注**：两处试探性改动已回退，未进入批次 52 提交。按硬规则 6 记录。

- [ ] **IL：入口函数读取改名选择性导入的别名 `{ base as b }` 报「变量未声明」**
  - **来源**：批次 52 选择性导入收口后的自测探针 `/tmp/b52sel/fn_renamed.old8`（函数在导入前）与 `fn_renamed_after.old8`（函数在导入后）：`func f() -> int { return b }` + `import { base as b } from "./mod.old8"`。
  - **现象**：`-f`/`-vm` 输出 `41`；`-il` 两种声明顺序均编译期报 `变量 'b' 未声明`。改名绑定只落在导入方的顶层局部副本，入口函数体按全局槽位解析裸名，看不到该副本；未改名的选择性导入因槽位传播碰巧可读。
  - **待办**：入口作用域为改名选择性绑定建立可被函数体共享的存储（全局槽位或捕获单元），并保证顶层读写与函数读取同一份；与普通导入的提升/重赋值语义（批次 50）对齐后再补跨模式回归。按硬规则 6 记录。

- [ ] **IL：选择性导入的变量被入口重赋值后，读取该变量的入口函数报运行期 `NAME_ERROR`**
  - **来源**：批次 52 自测探针 `/tmp/b52sel/sel_listed_reassign.old8`：`import { base }` + `func f() { return base }` + `base <- 7`。
  - **现象**：`-f`/`-vm` 输出 `41/7/42`（入口函数读入口绑定，模块函数读模块存储）；`-il` 运行期报 `名称 'base' 未定义`。入口函数按模块导入槽位解析 `base`，而顶层重赋值落在入口自己的绑定，二者不一致。
  - **待办**：选择性导入的入口绑定与函数体读取统一到同一存储，重赋值后函数读到新值；参考普通导入在 `GlobalVariableAnalysis` 下的槽位提升路径。按硬规则 6 记录。

- [x] **构建告警：两处 xUnit 分析器告警（与批次 52 无关）**
  - **来源**：批次 52 全量 `dotnet build Old8Lang.sln -c Release --no-incremental` 暴露（0 错误 / 2 警告）。
  - **现象**：`tests/Old8Lang.Tests.Conformance/Language/Types/ModulesTypesConformanceTests.cs:1151`（xUnit2031：`Assert.Single` 前用 `Where` 过滤）、`tests/Old8Lang.Tests.LanguageServer/Handlers/Visualization/SemanticTokensHandlerTests.cs:195`（xUnit2002：对值类型 `ImmutableArray<int>` 断言 `NotNull`）。
  - **处置（2026-12-13 E7 收口）**：前者改为 `Assert.Single(Cases, predicate)`；后者改为断言 `result.Data.IsDefault == false` 并去掉无意义的值类型 `!` 抑制。详见治理方案 `test.md` E7 验收段。
