# 第三阶段独立审核 R1

2026-12-18，Codex 通过 Herdr 直接分派 agy（wD:pG），审核完整 3.1–3.6 差异。结论不通过。以下保留终端报告，修复前逐项复现核实。用户的 Docs/README.md、Docs/examples 与 Todo 文档示例段排除在范围外。

OLD8-S3-31-36-REVIEW-01（第三阶段 3.1–3.6）
  • 审核对象：/Users/luckyfish/Documents/Project/RiderProjects/Old8Lang 本地 master 工作树相对 HEAD
  1f30de1ffe78eb9506f4c7fbefa0de9f73dbd8c3 的第三阶段 3.1–3.6 完整差异（含 untracked 新文件）。
  • 排除范围：已排除用户并发文档改动（Docs/README.md、Docs/examples/*、changes/Todo.
  md「文档示例编写中发现」）；未触碰任何仓库文件，未进入第四阶段/VM 独立提速/IDE 独立方案。
  • 最终结论：不通过（BLOCKED）。虽然 7075 通过/2 跳过，但存在架构平行重写、C1 后端未接通与重载误判、C2
  多处空值流分析健全性漏洞及 const 全面误报、C3 枚举快速修复破坏语义与错误限定误覆盖、C4/C5
  关键入口缺失与崩溃等阻断问题。
  ──────
  一、阻断问题清单（按严重度）
  P0（架构与核心语义阻断）
  P0-1：平行重建第二套类型/符号/推断系统，C1 未接入实际执行后端（Interpreter / IL / VM）
  • 文件与行号：
      • Old8Lang.Runtime/Semantic/StaticSemanticAnalyzer.cs:92-160
      • Old8Lang.Runtime/Semantic/StaticSemanticAnalyzer.Expressions.cs:576-635, L878-L998, L1208-L1215, L1662-L1691
      • Old8Lang.Runtime/Semantic/StaticType.cs:10-470
      • Old8Lang.Interpreter/、Old8Lang.Compiler/、Old8Lang.VirtualMachine/、Old8Lang.Hosting/（0 行改动）
  • 触发条件与可复现证据：
      • 运行带 Lambda 的泛型函数调用：
        record User(name:string, age:int) {}
        func MapOne<T, U>(item:T, selector:function<T, U>) -> U { return selector(item) }
        u <- User("Alice", 20)
        res <- MapOne(u, (x) -> x.name)
        PrintLine(res)
      • 实测：Old8Lang.App check --type-check strict 返回 EXIT=0（声称推断成功），但 -f / -il / -vm
      三端全部失败（EXIT=1）：[INVALID_OPERATION_ERROR] 无法推断泛型函数 'MapOne'
      的类型参数，请使用显式类型参数调用：MapOne<类型>(...)。
  • 根因：
      1. StaticSemanticAnalyzer（~5,258 行）自建了
      StaticType、自建符号表（Functions/Classes/Enums/Globals/ScopeInfo）、硬编码 LookupBuiltinMember /
      ResolveCollectionMethod / IsBuiltinFunctionName（甚至残留第二阶段已删除的 jsonserializerecord），违背
      changes/2026-12-16-第二至第四阶段语言演进/spec.md:42「不能重写为第二套互不相干的求解器」与
      changes/2026-12-16-第二至第四阶段语言演进/design.md:185 复用
      TypeConstraintCollector/TypeConstraintSolver/TypeUnifier/GenericTypeInference 的要求。
      2. 所谓「复用」仅具形式：TypeConstraintCollector 0 处调用；GenericTypeInference 构造时传入空 new
      TypeAnnotationManager(new VariateManager())（无任何用户类型注册）；TypeConstraintSolver 仅在
      TrySolveFlatGenericConflict 20 行内对扁平 CLR 原始类型冲突新建空上下文并无视 _options 读取全局
      TypeInferenceConfig.Instance；3.0 SemanticAnalysisSnapshot 在 CLI 下恒为
      null，在局部变量（Statements.cs:583）和 Lambda 参数（Expressions.cs:2034）甚至未调用 BindingIdentity。
      3. 三执行后端完全未接入 C1 推断；c1_lambda_context.old8 仅调用已有非泛型运行时扩展 AsLazy().
      Where/Select/ToList，无法证明 IL/VM 泛型/Lambda 推断选择。
  P0-2：C2 与 B1 冲突——所有 name : const <- expr 只读绑定在 checked/strict 下全面报 O8-TYPE-001
  • 文件与行号：
      • Old8Lang.Runtime/Semantic/StaticSemanticAnalyzer.Statements.cs:471-520, L582
      • Old8Lang.Runtime/Semantic/StaticType.cs:210-223
  • 触发条件与可复现证据：
      • 任意合法只读绑定（B1 唯一只读声明语法）：x : const <- 123 或 s : const <- "hello"。
      • 实测：Old8Lang.App check（#!typecheck strict）返回 EXIT=1：
      error O8-TYPE-001: 赋值类型 int 与变量 'x' 的注解 const 冲突：类型不匹配：int 无法赋给 const。
  • 根因：StaticType.Parse("const") 将 const 当作用户类名 const，AnalyzeSetStatement 未识别 const
  只读修饰，既触发类型冲突误报，又将所有局部变量硬编码为 IsMutable = true（L582），反而将可变函数参数硬编码为
  IsMutable = false（L338），与 C2「稳定只读局部可保留，共享/可变状态撤销」完全相反。
  P0-3：C3 枚举缺支快速修复生成非法未限定模式，静默改写语义并引入 O8-UNR-001
  • 文件与行号：
      • Old8Lang.Runtime/Semantic/StaticSemanticAnalyzer.Checks.cs:337-347, L401-L422
      • Old8Lang.LanguageServer/Services/Stage3SemanticService.cs:137-144
      • 对应错误测试断言：tests/Old8Lang.Tests.Runtime/Semantic/Stage3MatrixTests.cs:887, L911
  • 触发条件与可复现证据：
      • 对缺少 Color.Blue 的 match c { case Color.Red -> 1 } 应用 QuickFix，生成：
        case Blue -> throw "unhandled case"
        case _ -> throw "unhandled case"

      • 实测对修复后源码运行 Old8Lang.App check：
      warning O8-UNR-001: 此分支位于已经覆盖全部取值的无守卫分支之后，不可达。
  • 根因：match 中枚举成员必须限定为 Color.Blue；未限定的 case Blue -> ... 被解析为变量绑定（PatternType.
  VariableBinding），吞掉所有后续取值（包括非法值与紧随其后的 case _）。且 ValidateQuickFix 只过滤 d.IsError，因 O8-
  UNR-001 即使在 strict 也为
  Warning（Old8Lang.Runtime/Semantic/StaticSemanticAnalyzer.cs:683-684），导致校验放行该破坏性修复。
  ──────
  P1（功能正确性、流分析健全性与关键缺口）
  P1-1：C1 重载试用 TrialCandidate 无条件返回 Valid = true，显式类型 Lambda 也被误判歧义
  • 文件与行号：
      • Old8Lang.Runtime/Semantic/StaticSemanticAnalyzer.Expressions.cs:1269-1277, L1514, L1743-L1772
  • 触发条件与可复现证据：
    #!typecheck strict
    func run(f:function<int, int>) -> int { return f(1) }
    func run(f:function<string, string>) -> string { return f("a") }
    r <- run((x:int) -> x + 1)

      • 实测：Old8Lang.App check 返回 EXIT=1：error O8-TYPE-002: 调用 'run' 存在 2 个同分候选。
  • 根因：MatchCandidateArguments 跳过所有 LambdaExpression（L1514），随后 TrialCandidate（L1759-1761）无论
  AnalyzeCandidateBody/AnalyzeLambda 是否发生参数或返回冲突，都硬编码 return (true, reason, result)，导致任何含
  Lambda 参数的重载组全部判为同分歧义。
  P1-2：C2 可空流分析存在三处典型健全性漏洞（while 退出、try/catch 异常边、闭包延后调用）
  • 文件与行号：
      • while 循环：Old8Lang.Runtime/Semantic/StaticSemanticAnalyzer.Statements.cs:951-969
      • try/catch 异常边：Old8Lang.Runtime/Semantic/StaticSemanticAnalyzer.Statements.cs:1077-1114
      • 闭包捕获修改：Old8Lang.Runtime/Semantic/StaticSemanticAnalyzer.Expressions.cs:2126-2138
  • 可复现证据（均为 #!typecheck strict，实测 Old8Lang.App check 全部误返回 EXIT=0、0 诊断）：
      1. while 退出：s:string? <- "init"; while s != null { s <- nextOrNull() }; return s.Length —— 正常退出时 s
      必为 null，但 L952 将真条件 ApplyConditionPremise(..., true, loopFlow) 重新写入 loopFlow，再与 entryFlow
      合并，导致循环后误判 s 仍为非空。
      2. try/catch 异常边：if s == null { return 0 }; try { s <- null; mayThrow() } catch (e) { return s.Length } ——
      catch 直接 CopyFrom(entry)，未撤销 try 块内在抛错前已发生的 s <- null 写入，导致 catch 中误判 s 非空。
      3. 闭包延后调用：wipe <- () -> { s <- null }; if s == null { return 0 }; wipe(); return s.Length ——
      AnalyzeLambda 仅在 Lambda
      定义处撤销证明，未在后续调用闭包（或任何可能触发捕获修改的调用）处撤销，导致判空后调用 wipe() 仍误判 s 非空。
  P1-3：C3 枚举匹配剥离枚举类型前缀，导致其他枚举同名成员误覆盖；跨文件缓存实际为「只写不读」
  • 文件与行号：
      • 剥离前缀：Old8Lang.Runtime/Semantic/StaticSemanticAnalyzer.Checks.cs:288-299, L369-L385
      •
      只写缓存：Old8Lang.Runtime/Semantic/StaticSemanticModels.cs:236-252、Old8Lang.Runtime/Semantic/StaticSemanticA
      nalyzer.cs:531-556
      • LSP 未注入 ModuleProvider：Old8Lang.LanguageServer/Services/Stage3SemanticService.cs:56-71
  • 触发条件与可复现证据：
      1. enum Color { Red, Blue }; enum Other { Red, Blue }; match c { case Other.Red -> 1; case Color.Blue -> 2 }
      —— 实测 check 仅报「缺少默认分支」，漏报缺失的 Color.Red，因为 LabelForExpression 对 Operation(Dot) 只返回右侧
      Red。
      2. StaticSemanticAnalysisCache.TryGetModule 在全仓 0 处调用（只调用
      StoreModule），C3_CrossFileNewEnumMember_InvalidatesCachedModuleSummary
      实际从未命中缓存，无法证明缓存失效逻辑正确。
      3. LSP Stage3SemanticService.AnalyzeAndAttach 未提供 ModuleProvider，LoadModule 直接 File.ReadAllText
      读盘，编辑器中未保存的跨文件枚举新增/修改不会反映到调用方诊断。


  P1-4：C5 仅接入诊断/内联提示/单文件代码操作，未接入补全/签名/悬停及 record/具名元组重命名
  • 文件与行号：
      • Old8Lang.LanguageServer/Handlers/{CompletionHandler,HoverHandler,SignatureHelpHandler,RenameHandler}.cs 与
      Services/{BindingResolver,TypeResolver,CallResolutionService}.cs 均 0 行修改。
      •
      tests/Old8Lang.Tests.LanguageServer/Protocol/Stage3LspProtocolTests.cs:431-471、tests/Old8Lang.Tests.Integrati
      on/IdeFormattingAndCodeActionTests.cs:350-364
  • 验收缺口：
      • 违背
      changes/2026-12-16-第二至第四阶段语言演进/spec.md:14「在集合回调里自动补全成员」、changes/2026-12-16-第二至第
      四阶段语言演进/design.md:229-23 与
      changes/2026-12-16-第二至第四阶段语言演进/task.md:38「扩展已有成员提示、内联类型、签名、代码操作与重命名服务」
      。
      • 测试中 Rename_UsesVersionedEdits_AndSkipsCommentsAndStrings 与桌面集成测试均只重命名普通局部变量 target <-
      1，未测试 record 字段、with 更新、初始化器或具名元组重命名。
      • required 类属性与对象初始化器在 StaticSemanticAnalyzer 中未实现（StaticSemanticAnalyzer.cs:311, 363-375 误将
      string.IsNullOrWhiteSpace(recordField.Type) 当作 IsRequired，且未处理 ClassPropertyDeclaration /
      对象初始化器，实测 ServiceConfig() {} 缺 required host 返回 EXIT=0），record with 更新类型错误同样漏报（实测 u
      with { age <- "not_an_int" } 返回 EXIT=0）。
  P1-5：C4 CLI 命令 -f / -il / -vm 缺少文件名时未处理异常导致崩溃
  • 文件与行号：
      • apps/Old8Lang.App/Commands/FromFileCommand.cs:30-39
      • apps/Old8Lang.App/Commands/CompilerCommand.cs:36-45
      • apps/Old8Lang.App/Commands/VMCommand.cs:34-43
  • 触发条件与可复现证据：
      • 实测：dotnet apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll -f --type-check strict
      • 输出：命令执行错误: Index was outside the bounds of the array. 错误类型:
      IndexOutOfRangeException（EXIT=1）。
  • 根因：CompileBytecodeCommand 在 args = typeCheckOption.RemainingArgs 后检查了 args.Length < 1，但
  FromFileCommand、CompilerCommand、VMCommand 遗漏该检查，直接访问 args[0]。
  ──────
  P2（边界缺陷与质量问题）
  1. CRLF 文件 QuickFix 偏移错位 &
  括号扫描未跳过字符串/注释：Old8Lang.Runtime/Semantic/StaticSemanticAnalyzer.Checks.cs:430-448 将 \r\n 规范化后的
  startOffset 用于未规范化的 source.IndexOf('{', startOffset)，再把未规范化偏移传回规范化的 OffsetToPosition；且扫描
  {/} 不跳过字符串字面量与注释。
  2. 诊断区间全部为零宽度：Old8Lang.Runtime/Semantic/StaticSemanticAnalyzer.cs:701-703 构造 StaticSemanticDiagnostic
  时恒设 EndLine = line, EndColumn = column。
  3. 无返回注解纯互递归未触发 O8-TYPE-003：Old8Lang.Runtime/Semantic/StaticSemanticAnalyzer.Statements.cs:270
  先将声明加入 _analyzedDeclarations，导致 func a(n:int) { return b(n-1) }; func b(n:int) { return a(n-1) } 在
  EnsureFunctionReturnInferred 时早退为 Unknown 而绕过 _activeInferenceKeys 环检测（实测 check 返回 EXIT=0）。
  4. PrimaryParser.PatternMatching.cs
  枚举常量模式不支持守卫：Old8Lang.Syntax/LangParser/Parsers/PrimaryParser.PatternMatching.cs:124-130 仅解析 case
  Color.Red -> ...，不支持 case Color.Red if cond -> ...。
  5. check 子命令缺少显式目标后端参数且未传
  ExplicitTargetRequested：apps/Old8Lang.App/Commands/CheckCommand.cs:70-77 只能从 o8package.json
  推算模式，无法按设计检查用户明确选定的目标后端集合（changes/2026-12-16-第二至第四阶段语言演进/design.md:223）。
  ──────
  二、合规定项核对
  • 关键词登记与公共 API：
      • 未新增任何关键字或 LangTokenType / ContextualKeywordType（Old8Lang.Core/ 0 改动）；#!typecheck 复用已有
      FileHeaderDirective；PrimaryParser.PatternMatching.cs 按 Identifier + Dot 解析，无手写关键字字符串分派。
      • GenericTypeInference.cs 新增 2 个公共包装方法（TryMatchTypePattern、InferTypeArgumentsFromPatterns）与
      ProjectConfig.cs 新增 Old8LangConfig.TypeCheck 符合设计；Program.cs:176 对 check 与 -s 跳过 DSL 插件加载，满足
      check 严格无执行。
  • 3.6 Lambda 简写评审：
      • 仅在 changes/2026-12-16-第二至第四阶段语言演进/design.md:332-338 与 test.md §23.4
      给出暂缓评审结论，未新增任何未授权语法，合规。
  • 范围与卫生：
      • resource-index.json 与 manifest.json 仅登记 stage_3/c1_lambda_context.old8 与 stage_3/enum_member_match.
      old8，未夹带第四阶段或排除项。

  ──────
  三、缺失功能 vs 未验证 UI 区分

  • 缺失/未交付功能（必须修复后方可验收）：
      1. C1 在现有类型/约束求解器与三后端（尤其 IL/VM 泛型/Lambda 实参）的真实接入与重载试用修复（P0-1、P1-1）。
      2. C2 const 只读绑定支持及 while / try-catch / 延后闭包调用的可空流健全性修复（P0-2、P1-2）。
      3. C3 枚举限定模式修复、跨枚举前缀校验、有效缓存读取与 LSP 内存模块提供者（P0-3、P1-3）。
      4. C5 补全（集合回调成员补全）、签名/悬停、record/具名元组重命名、required 属性初始化器检查（P1-4）。
      5. C4 -f/-il/-vm 缺文件名参数校验（P1-5）。
  • 未验证 UI（已诚实记录于 test.md §23.6，不混淆为缺失功能）：
      • 实际 VS Code Extension Host 窗口手工 UI 交互、桌面 Avalonia IDE 窗口手工 UI
      验收、真实用户数据、性能档/环境依赖档。

  ──────
  四、给 Codex 的最终裁定

  不通过（BLOCKED）。不能以当前 7075 通过的门禁结果验收第三阶段 3.1–3.6；需先解决上述 P0（3 项）与 P1（5
  项）阻断问题，并补充覆盖上述反例的回归测试（特别是三模式泛型 Lambda 实参、显式 Lambda 重载、const、C2
  三类健全性反例、C3 枚举 QuickFix 应用后零新诊断/跨枚举隔离、C5 回调补全与 record 重命名）后再行复审。
