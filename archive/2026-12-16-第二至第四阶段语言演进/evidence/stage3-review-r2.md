# 第三阶段全量复审 R2

2026-12-18，Codex 直接安排 agy 对 R1 修复后的完整最终 diff 复审，结论不通过。以下为终端报告，修复前逐项核实。

OLD8-S3-31-36-REVIEW-02（第三阶段 3.1–3.6 R1 修复后全量复审）
  • 审核对象：/Users/luckyfish/Documents/Project/RiderProjects/Old8Lang 本地 master 相对 HEAD
  1f30de1ffe78eb9506f4c7fbefa0de9f73dbd8c3 的第三阶段 3.1–3.6 完整差异（52 个已跟踪修改文件 + 全部 Stage 3
  新增未跟踪文件）。
  • 排除范围：已排除用户并发文档改动（Docs/README.md、Docs/examples/*、changes/Todo.
  md「文档示例编写中发现」）；严格只读，未修改任何仓库文件，未进入第四阶段/VM 独立提速/IDE 独立方案。
  • 最终结论：不通过（BLOCKED — 剩余 2 项 P1 阻断 + 1 项 P2）。原 R1 全部 3 项 P0、5 项 P1、5 项 P2
  的反例均已复验修复且未见 Parser Golden/旧行为回归，但在 R2 全量扩展复测中发现两项直接触及 C1/C4 验收契约的跨模式与
  CLI-LSP 一致性阻断问题。
  ──────
  一、R1 原阻断项复验结果（全部已修复）

   R1 编号                                     │ 复验方式与实测结论
  ─────────────────────────────────────────────┼────────────────────────────────────────────────────────────────────
   P0-1 架构复用与后端接入                     │ 已修复（但见下方 R2-P1-1 新发现）：RuntimeSemanticBridge 接入
                                               │ GlobalFunctionRegistry /
                                               │ InstanceMethodRegistry；SemanticSymbolIdentity 与
                                               │ StaticReadOnlySnapshotBuilder 对齐 3.0
                                               │ 身份与快照；TypeInferenceConfig.CreateScoped
                                               │ 隔离配置；TypeConstraintCollector / TypeConstraintSolver /
                                               │ TypeUnifier / GenericTypeInference 已接入；MapOne(u, (x) ->
                                               │ x.name) 在 -f/-il/-vm 均输出 Alice、退出 0。
   P0-2 const 误报                             │ 已修复：x : const <- 123 与 s : const <- "hello" 跨 await 在
                                               │ strict 下均通过；对 const 重赋值正确报 O8-TYPE-001: 只读变量 'x'
                                               │ 不能重新赋值。
   P0-3 枚举 QuickFix                          │ 已修复：生成限定模式 case Color.Blue + case _；ValidateQuickFix
                                               │ 拒绝任意新增诊断（含 O8-UNR-001）；CRLF 与字符串/注释中 {}
                                               │ 扫描通过。
   P1-1 Lambda 重载试用                        │ 已修复：run((x:int) -> x + 1) 在 strict 下唯一选中、退出 0。
   P1-2 C2 三类健全性                          │ 已修复：while 退出、try/catch 异常边、延后闭包调用三类反例在
                                               │ check（strict）下全部正确报 O8-NULL-001（退出 1）。
   P1-3 C3 前缀/缓存/LSP 内存模块              │ 已修复：Other.Red 不再覆盖 Color.Red（正确报缺
                                               │ Color.Red）；StaticSemanticAnalysisCache.TryGetModule /
                                               │ TryGetModuleInfo 已实际读取并按哈希失效；LSP
                                               │ Stage3SemanticService.BuildWorkspaceModuleProvider
                                               │ 已接入未保存编辑器缓冲。
   P1-4 C5 补全/签名/悬停/重命名/required/with │ 已修复：复用既有
                                               │ CompletionHandler/HoverHandler/SignatureHelpHandler/RenameHandler/
                                               │ MemberChainAnalyzer/TypeResolver/SymbolTableBuilder +
                                               │ StructuralRenameService；ServiceConfig() {} 报缺 required host、u
                                               │ with { age <- "not_an_int" } 报 O8-TYPE-001；集合回调省略 Lambda
                                               │ 参数成员补全与 record/具名元组重命名已通过协议回归，Parser Golden
                                               │ 8/8 零漂移（FieldNamePositions 保持 internal +
                                               │ InternalsVisibleTo）。
   P1-5 CLI 缺文件名崩溃                       │ 已修复：-f/-il/-vm/-c 仅传 --type-check strict 均输出「错误:
                                               │ 缺少文件参数」并退出 1，无 IndexOutOfRangeException。
   P2-1..P2-5                                  │ 已修复：CRLF/括号扫描、非零宽诊断区间、纯互递归 O8-TYPE-
                                               │ 003、枚举常量守卫 enum_guard_match.old8 三模式输出一致、check --
                                               │ target 生效（但见下方 R2-P1-2）。
  ──────
  二、R2 全量复审发现的剩余/新增问题
  R2-P1-1（阻断）：C1 泛型+Lambda 后端推断两处契约失败——参数顺序违背「先非 Lambda 后 Lambda」，且 list<User>
  泛型投影在 -f/-il 失败而 -vm 通过

  • 文件与行号：
      • Old8Lang.Runtime/TypeSystem/GenericTypeInference.cs:96-134（单趟从左到右遍历，未先约束非 Lambda 参数）
      • Old8Lang.Runtime/TypeSystem/GenericTypeInference.cs:245-246, L277-L282（解释器 ListLangValue 未提取元素类型
      list<User>）
      • Old8Lang.Runtime/Compiler/Specialization/GenericMethodSpecializer.cs:88-90（IL TypeInferenceVisitor 将
      list<User> 降级为 CLR List<object> -> list<any>，导致 T 绑定为 any、ResolveClrMemberType 失败）
  • 触发条件与可复现证据：
      1. 反例 A（Lambda 在非 Lambda 之前）：
        record User(name:string, age:int) {}
        func MapRev<T, U>(f:function<T, U>, item:T) -> U { return f(item) }
        u <- User("Alice", 20)
        PrintLine(MapRev((x) -> x.name, u))
          • 实测：-f / -il / -vm 三端全部失败（EXIT=1）：[INVALID_OPERATION_ERROR] 无法推断泛型函数 'MapRev'
          的类型参数。
          • 违背 design.md §2 C1 第 1 条「先约束非 Lambda 参数和接收者」。
      2. 反例 B（list<User> 泛型投影）：
        record User(name:string, age:int) {}
        func MapList<T, U>(items:list<T>, selector:function<T, U>) -> list<U> {
            out <- {}
            for item in items { out.Add(selector(item)) }
            return out
        }
        func Names(users:list<User>) -> list<string> {
            return MapList(users, (u) -> u.name)
        }
        PrintLine(Names({User("Alice", 20), User("Bob", 17)}))
          • 实测：-vm 成功输出 ["Alice", "Bob"]（EXIT=0），而 -f 与 -il 均失败（EXIT=1）：[INVALID_OPERATION_ERROR]
          无法推断泛型函数 'MapList' 的类型参数。
          • 三端跨模式不一致，且直接触及 changes/2026-12-16-第二至第四阶段语言演进/spec.md:28
          核心验收场景「list<User> 经投影推断为 list<string>」。

  • 根因：
      1. InferTypeArgumentsFromParameters（Old8Lang.Runtime/TypeSystem/GenericTypeInference.cs:96-134）未做「非
      Lambda 实参优先、Lambda 实参第二趟」的两阶段约束。
      2. 解释器 GetTypeInfoFromValue 与 IL GenericMethodSpecializer 未保留列表变量/形参的元素类型信息（如
      list<User>），而 VM 通过 TryGetStaticTypeName 保留了 "list<User>"，导致三模式行为分裂。
  R2-P1-2（阻断）：C4 check --target il 对 import "Gui" 未报告 O8-MODE-001，与 LSP 诊断不一致

  • 文件与行号：
      • apps/Old8Lang.App/Commands/CheckCommand.cs:81-91
      • Old8Lang.Runtime/Semantic/StaticSemanticAnalyzer.cs:408-424（ProcessImport 仅记录外部模块，未按 Mode 检查
      Gui 等后端受限模块）
  • 触发条件与可复现证据：
      • 源码：import "Gui"\nPrintLine(1)
      • 实测：Old8Lang.App check c4_gui_target.old8 --target il --type-check strict 返回 EXIT=0，无 O8-MODE-
      001；而同一源码在 LSP 切至 il 模式时明确报告 O8-MODE-001（见
      tests/Old8Lang.Tests.LanguageServer/Protocol/Stage3LspProtocolTests.cs:281-318）。
  • 根因：LSP 侧 O8-MODE-001 由 3.0 ReadOnlySemanticModelBuilder / SemanticAnalyzer 的模式限制规则产出，而 CLI check
  只走 StaticSemanticAnalyzer，后者未共享导入模块/语言特性的后端限制清单，违背
  changes/2026-12-16-第二至第四阶段语言演进/spec.md:14「CLI、桌面和 VS Code 对同一快照一致」与
  changes/2026-12-16-第二至第四阶段语言演进/design.md:223 的目标后端校验要求。
  R2-P2-1（非阻断质量项）：C3 已有无守卫分支后紧跟同标签带守卫分支未报 O8-UNR-001
  • 文件与行号：Old8Lang.Runtime/Semantic/StaticSemanticAnalyzer.Checks.cs:115-121
  • 触发条件与可复现证据：
      • match c { case Color.Red -> 1; case Color.Red if flag -> 2; case _ -> 0 }
      • 实测：check 返回 EXIT=0，未报告第二支 case Color.Red if flag 不可达。
  • 根因：L115 条件写了 else if (!info.HasGuard && info.Label is not null && covered.Contains(info.Label))，因
  covered 仅收集无守卫已覆盖标签，后续任何同标签分支（无论是否带 guard）均已完全被遮蔽，不应以 !info.HasGuard 豁免。
  ──────
  三、合规核对与未验证 UI 声明

  • 关键词与公共 API：Old8Lang.Core/ 0 改动，未新增任何保留字或上下文关键字；3.6 仍保持暂缓评审、无新增 Lambda
  简写语法；Docs/CHANGELOG.md 仅记录语法/API 变化；manifest.json / resource-index.json 干净。
  • 未验证项（与 test.md §24.5 一致，不混淆为缺失功能）：
      • 未启动实际 VS Code Extension Host 窗口手工 UI 验收（补全/悬停/签名/修复/撤销可视交互）；
      • 未启动桌面 Avalonia IDE 窗口手工 UI 验收；
      • 未运行性能档、环境依赖档或真实用户数据测试。

  ──────
  四、给 Codex 的最终裁定

  不通过（BLOCKED）。R1 修复质量较高，原 13 项问题均已真实落地，但需收口以下 2 项 P1 阻断（建议顺手带修 1 项
  P2）并补对应三模式与 CLI 回归后即可放行：

  1. R2-P1-1：GenericTypeInference.InferTypeArgumentsFromParameters 改为先约束非 Lambda 实参再约束 Lambda
  实参；补齐解释器/IL 对 list<T>（含形参注解/元素类型）的泛型实参提取，使 MapRev((x) -> x.name, u) 与 MapList(users,
  (u) -> u.name) 在 -f/-il/-vm 三端一致通过。
  2. R2-P1-2：让 StaticSemanticAnalyzer / check --target il|vm 复用同一套后端受限模块/特性规则（如 import "Gui" 在
  il 下报 O8-MODE-001），保证 CLI 与 LSP 对同一快照诊断一致。
  3. R2-P2-1（建议顺修）：Old8Lang.Runtime/Semantic/StaticSemanticAnalyzer.Checks.cs:115 去掉 !info.HasGuard
  豁免，使无守卫同标签之后的带守卫重复分支正确报 O8-UNR-001。
