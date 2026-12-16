# 实施与验收清单

编号与[可独立评审的改动](plan.md#可独立评审的改动)一致。下列勾选表示代码与自动化回归已落地并可在本机复现；涉及真实桌面交互、干净 VSIX 宿主、跨平台与性能采样的条目保留未勾选，并在括号内注明已验证部分与待验部分。完整命令与结果见[测试记录](test.md#实施后自动化验证2026-12-16)。

## 已完成的调研

- [x] 核对首轮记录及真实代码路径，区分服务端、Core、扩展和界面。
- [x] 对照 Rider、C# Dev Kit、rust-analyzer、gopls，整理[场景和差距](spec.md)。
- [x] 实测动作筛选、参数提示、五种格式化输入和五种引用规模，记录[测试基线](test.md)。
- [x] 建立[实现设计](design.md)、分批计划与验收条件。

## 0 · 复现和基线

- [x] C1 将 A、B、E 的探针转入相应进程测试，记录修复前响应。保留负例，不让测试长期以错误行为为成功条件。（基线记录保留在 [test.md](test.md)；真实进程测试见 `IdeFormattingAndCodeActionTests`、`FormattingServiceTests`、`CodeLensHandlerTests`）
- [ ] C1 在临时工作区复制双根样例，隔离会话与设置。记录桌面发布版、干净 VSIX 与多根配置。（自动化已覆盖多根配置/检查/层次隔离：`ProjectConfigurationAndInspectionTests`、`CallHierarchyHandlerTests`、`TypeHierarchyHandlerTests`；桌面发布版与干净 VSIX 待人工记录）
- [ ] C1 复核首轮取消保存、索引状态、测试树调试和性能采样，按原任务编号回填结果。（本轮保留了既有自动回归；LanguageServer 性能档 `LspPerformanceBaselineTests` 4/4 通过，真实宿主复核与 UI 性能采样待执行）

## 1 · 修复编辑操作

- [x] A1 验证初始化声明和 only 的父类、子类、并集、无匹配与缺省请求。（`CodeActionSafetyTests`、`CodeActionHandlerTests` 及 Core 分组/禁用理由测试）
- [ ] A1 在 Core 解析禁用理由，在桌面用键盘和鼠标验证不可提交。VS Code 验证原生命令筛选。（Core 禁用理由/分组与协议筛选已由 `IdeRiderExperienceTests`、`CodeActionSafetyTests` 和扩展无头测试覆盖；真实键鼠与已安装 VS Code 命令菜单待验）
- [x] A2 首条诊断带稳定编号。测试修改消息、无编号旧诊断、其他来源和失效版本。（`CodeActionSafetyTests`、`IdeFormattingAndCodeActionTests`、`ProjectConfigurationAndInspectionTests`）
- [x] A2 按读取或调用上下文生成候选。保留大小写修复、模块别名和自动导入的现有正例。（`CodeActionSafetyTests`、`AutoImportTests`、`PackageIndexAutoImportTests`、`RestrictedRefactoringTests`）
- [ ] A2 对生成编辑检查当前快照，验证预览期间重新输入、切页和外部写入。（服务端版本化编辑、过期诊断与冲突自动测试通过；真实桌面/VS Code 预览期间交互待验）

## 2 · 阅读和导航

- [x] E1 核对 0、1、199、200、205 次调用，标题、完整去重位置、声明开关一致。（`CodeLensHandlerTests.Handle_ReferenceBoundaries_*`、`IdeFormattingAndCodeActionTests.LspClient_RealProcess_CodeLensAndReferencesAgreeAtBoundaryCounts`）
- [x] E1 核对同名跨根、别名、局部遮蔽、类成员与截断索引。验证旧客户端兼容行为。（`ProjectBindingResolverTests`、`ReferencesHandlerTests`、`CallHierarchyHandlerTests`、`TypeHierarchyHandlerTests`、`WorkspaceIndexTests`；镜头元数据兼容由 `CodeLensHandlerTests` 与扩展 `ideSupport` 无头测试覆盖）
- [x] D1 记录服务能力、请求代次与可视区。旧响应、取消和服务重启不污染当前缓冲。（`IdeRiderExperienceTests.LspRequestCoordinator_*`、`MainViewModel` 装饰刷新与 `IdeFormattingAndCodeActionTests`）
- [ ] D1 接通参数名与引用命令，验证复制、点击、滚动、撤销和高对比主题。（实现已接入；真实 Avalonia 交互与主题待人工验收）
- [ ] D2 分项接入高亮、扩选缩选、折叠、链接、语义令牌，每项均有关闭与降级路径。（实现与设置/能力开关自动测试已覆盖；真实编辑器交互待人工验收）
- [x] E2 统一显式导航入口。验证前进、后退、最后编辑、最近位置和多定义预览。（`NavigationHistory` / `MainViewModel` 自动测试与定义选择流程）
- [x] E2 保留双向调用位置，补类型上下游请求，覆盖递归与同一调用者多位置。（`IdeRiderExperienceTests.Hierarchy*`、`CallHierarchyHandlerTests`、`TypeHierarchyHandlerTests`）

## 3 · 提示和检查

- [x] F1 共用调用定位和参数映射，验证成员、可选参数、未知接收者与同名提示抑制。（`CallResolutionService`、`SymbolTableBuilder` 默认/params 参数元数据、`InlayHintHandlerTests` 可选参数与成员/抑制、`SignatureHelpHandlerTests` 默认值标记）
- [x] F1 桌面读取 SortText，验证来源、片段、主编辑与附加导入完整保留。（`IdeRiderExperienceTests.CompletionOrderingAndInlayComposition_*`、`CompletionHandler` 与 `ideSupport` 无头测试）
- [x] G1 按项目根发送配置、隔离临时调试后端，针对 Gui 验证切模式与诊断撤销。（`ProjectConfigurationAndInspectionTests`、`WorkspaceConfigurationStore`、`ClientCapabilityStore`）
- [x] G2 完成标准诊断能力试验，记录协议选择。检查未打开文件并覆盖取消、预算、重跑和打开文件去重。（选用协商私有 `old8lang/inspectProject`：需要取消/进度/覆盖范围语义；`ProjectConfigurationAndInspectionTests` 与 VS Code 无头 E2E 覆盖）
- [x] G2 验证删除、重命名、清单变更、依赖升级与关闭未保存文档后没有幽灵问题。（`ProjectConfigurationAndInspectionTests`）

## 4 · 测试和调试

- [ ] H1 区分断点、脚本和用例行标。两端按同一 CaseId 启动、定位、取消及重跑失败。（桌面行标模型与协议自动测试通过：`IdeRiderExperienceTests.TestGutterLookup_*`、`TestProtocolTests`、扩展 `testProtocol`/E2E；真实测试树与调试启动待人工验收）
- [x] H1 覆盖动态用例、重复名称、运行结束事件缺失和发现结果刷新。（`TestProtocolTests`、扩展无头测试、桌面测试事件归并）
- [x] H2 修正帧标识与来源映射。验证跨文件栈帧、继续后迟到响应、两个会话调试同一文件。（`InlineValuesHandlerTests`、`DebugProfilerService`、`debugAdapter.ts` 无头测试）
- [ ] H2 依次实测解释模式可探测位置、VM 和 IL 降级提示，记录各平台结果。（自动化协议已通过；真实调试命中与平台矩阵待人工验收）

## 5 · 受限重构

- [x] I1 覆盖九文件差异、不可写目标、版本冲突与部分写入恢复。（`IdeRiderExperienceTests.WorkspaceEditMultiFilePreview_*`、`IdeWorkspaceEditSafetyTests`、`WorkspaceEditCoordinator`）
- [x] I2 分开交付导入排版、批量修复、纯字面量内联与只读输入提取。每项先有拒绝用例。（`RestrictedRefactoringTests`、`OrganizeImportsAnalyzer`、`LocalBatchFixAnalyzer`、`InlineVariableAnalyzer`、`ExtractVariableAnalyzer`）
- [x] J1 提供只读影响清单，与现有 F2 对照，记录可复用范围。（`ChangeSignatureTests`、`ChangeSignatureImpactHandler`、`IdeChangeSignatureImpactTests`）
- [x] J2 在无逃逸、非导出的参数改名案例中验证命名实参与函数体引用同步。任一不确定项阻止整组写入。（`ChangeSignatureTests`、`IdeChangeSignatureImpactTests`，含场景六计数优先、禁用应用与整组失效）

## 各批收尾

- [ ] 测默认档、适用性能档和已安装宿主，记录未执行项与遗留问题。（默认档 PR 门禁 `20261215T180221Z-4c67de4c` 全通过；LanguageServer 性能档 4/4、扩展 `npm test` 通过；真实桌面/干净 VSIX/跨平台宿主与 UI 性能采样未执行，记录见 [test.md](test.md#实施后自动化验证2026-12-16)）
- [x] 更新 DEVELOPER_TOOLS 和扩展使用说明。只有实际新增或修改语法、API 或配置格式才写 CHANGELOG。（`Docs/DEVELOPER_TOOLS.md`、`vscode-old8lang/README.md`、`Docs/CHANGELOG.md`）
- [x] 复核禁用开关与旧版回退路径，列明适用版本和用户可见限制。（能力协商/开关降级测试与文档已补；真实宿主版本矩阵未执行）
