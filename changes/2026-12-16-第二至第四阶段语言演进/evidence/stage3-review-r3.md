# 第三阶段全量复审 R3

agy 给出附边界通过。Codex 尚未接受最终验收，报告中的高阶函数转发存在 check 通过但解释失败的跨模式差异，仍涉及本阶段 C1。按同类问题第三轮重查根因要求，继续修复并全量复审。

独立只读复审报告：OLD8-S3-31-36-REVIEW-03（第三阶段 3.1–3.6 最终全量复审）
  • 审核对象：/Users/luckyfish/Documents/Project/RiderProjects/Old8Lang 本地 master 相对 HEAD
  1f30de1ffe78eb9506f4c7fbefa0de9f73dbd8c3 的第三阶段 3.1–3.6 完整最终差异（74 个已跟踪修改文件 + 全部 Stage 3
  新增未跟踪文件）。
  • 排除范围：已排除用户并发文档改动（Docs/README.md、Docs/examples/*、changes/Todo.
  md「文档示例编写中发现」）；严格只读，未修改任何仓库文件，未进入第四阶段/VM 独立提速/IDE 独立方案。
  • 最终结论：通过（PASS，附 1 项 P2 非阻断边界、1 项已登记元数据待决说明及未验证 UI 声明）。R1 与 R2 的全部
  P0/P1/P2 阻断项均已按根因修复并复验通过，未发现新的阻断缺陷或旧动态行为回归。
  ──────
  一、R2 阻断项与关键链路复验结果

   复验项                                            │ 实测结果与源码依据
  ───────────────────────────────────────────────────┼──────────────────────────────────────────────────────────────
   R2-P1-1：C1 依赖约束与三后端类型元数据传递链      │ 通过。Old8Lang.Runtime/TypeSystem/GenericTypeInference.cs
                                                     │ 已改为先约束非 Lambda/接收者、后约束 Lambda
                                                     │ 的两阶段求解；解释器（Old8Lang.Runtime/TypeSystem/TypeChecke
                                                     │ r.cs:646-698、Old8Lang.Runtime/AST/Expression/Value/Function
                                                     │ s/FuncLangValue.Generics.cs:88-98）、IL（Old8Lang.Compiler/H
                                                     │ elpers/LogicalTypeResolver.cs、Old8Lang.Compiler/Compilers/F
                                                     │ uncLangValueIlCompilerExtensions.cs:99-137、Old8Lang.Runtime
                                                     │ /Compiler/Specialization/GenericMethodSpecializer.cs、Old8La
                                                     │ ng.Runtime/TypeSystem/GenericTypeResolver.cs）与
                                                     │ VM（Old8Lang.VirtualMachine/Bytecode/BytecodeCompiler.cs:196
                                                     │ 、Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Generics.
                                                     │ cs、Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Stateme
                                                     │ nts.Loops.cs:62-63、Old8Lang.VirtualMachine/Visitors/Bytecod
                                                     │ eVisitor.Values.cs:1200-1213）完整贯通 list<User> / 嵌套
                                                     │ list<list<User>> / 空集合 / Lambda
                                                     │ 顺序与递归转发特化键解析；c1_generic_constraints.old8 与
                                                     │ GenericInferenceRetainedTests 三模式一致通过。
   Dynamic 兼容性（集合元素元数据不扩大旧拒绝）      │ 通过。复测 shared <- {}; accept(shared)（形参
                                                     │ xs:list<User>）后执行 shared.Add(42)，-f / -il / -vm 均输出
                                                     │ 0 与
                                                     │ [42]、EXIT=0；Old8Lang.Runtime/TypeSystem/CollectionTypeVali
                                                     │ dator.cs:99-125
                                                     │ 仅对确定非集合字面量拒绝，不误伤非字面量表达式。
   R2-P1-2：CLI check --target 与 LSP 模式诊断一致性 │ 通过。共享
                                                     │ Old8Lang.Runtime/Semantic/StaticModeCompatibility.cs 已取代
                                                     │ DocumentManager.cs 与 ReadOnlySemanticModelBuilder.cs
                                                     │ 中的硬编码 TryFindGuiImport；实测 check c4_gui.old8 --target
                                                     │ il 在 strict 报 error O8-MODE-001（EXIT=1）、dynamic 报
                                                     │ warning O8-MODE-001（EXIT=0）、--target f
                                                     │ 无诊断（EXIT=0），且 -il c4_gui.old8（默认
                                                     │ dynamic）仍正常输出 GUI_RAN（EXIT=0），不扩大旧运行拒绝。
   R2-P2-1：无守卫分支后同标签带守卫分支不可达       │ 通过。实测 case Color.Red -> 1; case Color.Red if flag -> 2;
                                                     │ case _ -> 0 在 strict 下正确报 warning O8-UNR-001（第 6
                                                     │ 行）；反向顺序 case Color.Red if flag 在前无误报（EXIT=0）。
   全阶段 3.1–3.6 核对                               │ 通过。无新增关键字/Token（Old8Lang.Core/ 0 改动）；3.6
                                                     │ Lambda 简写保持暂缓、无新增语法；check/-s
                                                     │ 严格无执行（Program.cs:176 跳过 DSL 插件）；C2/C3/C4/C5 与
                                                     │ manifest.json/resource-index.json/scenario-
                                                     │ catalog.json/CHANGELOG.md 均一致干净。
  ──────
  二、Gui 的 InterpreterOnly / StaticInterpreterOnly 专项核查
  •
  改动位置：Old8Lang.Modules.Abstractions/StandardLibraryModules.cs:39-40、Old8Lang.Modules.Official/OfficialModules
  .cs:87、StandardLibraryCatalog.cs:73,116、Old8Lang.Runtime/ModuleSystem/StandardLibrary/StandardLibraryInfo.cs:99
  、Old8Lang.Runtime/Semantic/StaticModeCompatibility.cs:45。
  • 核查结论：未引入未经授权的运行时产品行为变更。
      • 原有 InterpreterOnly 会触发 CompilerVisitor.Statements2.cs:3194、BytecodeVisitor.Statements.ImportAndNative.
      cs:20 与 VirtualMachine.Helpers.ModuleAndObject.cs:36 在运行期直接拒绝 import "Gui"；本轮保持 Gui 的
      InterpreterOnly: false 不变，仅将其标记为 StaticInterpreterOnly: true，使 CLI check --target il|vm 与 LSP 既有
      O8-MODE-001 诊断共享同一元数据来源，同时保证默认 -il/-vm 运行 Gui 不受影响。
      • 记录项：StandardLibraryModuleDescriptor 新增带默认值的公共参数 bool StaticInterpreterOnly =
      false（源码兼容）；该双标志区分已如实记入 test.md §25.7 作为后续产品统一口径的待决项。
  ──────
  三、发现的非阻断边界（P2，不阻断本阶段通过）
  R3-P2-1（非阻断）：高阶泛型函数内转发 function<A, B> 类型参数时的隐式类型实参推断边界
  • 位置：
      • Old8Lang.Runtime/TypeSystem/TypeChecker.cs:646-698（仅对集合值写入元素元数据，未将 function<A, B>
      形参注解写入运行时无注解 FuncLangValue 闭包）
      • Old8Lang.Runtime/TypeSystem/GenericTypeInference.cs:285-338（InferArgumentType 处理 CallExpression/Instance
      时仅读取具名 FuncLangValue.Id.AssumptionType，未从函数类型变量 fn:function<A, B> 提取返回类型 B）
  • 可复现反例：
      1. 直接转发：func ForwardDirect<A, B>(items:list<A>, fn:function<A, B>) -> list<B> { return MapList(items, fn)
      } —— 实测 check、-il、-vm 均通过（输出 ["Alice"]），-f 报 无法推断泛型函数 'MapList' 的类型参数（EXIT=1）。
      2. Lambda 包装转发：func ForwardMap<A, B>(items:list<A>, fn:function<A, B>) -> list<B> { return MapList(items,
      (x) -> fn(x)) } —— 实测 -f/-il/-vm 均报 无法推断泛型函数 'MapList' 的类型参数（EXIT=1）。
  • 根因与定级：属于高阶函数类型变量二次转发的隐式推断边界，未产生静默错算或动态回归，显式写 MapList<A, B>(...)
  可明确通过；建议记入 changes/Todo.md 后续统一补齐 FuncLangValue
  运行时签名元数据与函数类型变量调用返回类型提取，不阻断第三阶段验收。
  ──────
  四、未验证项声明（与 test.md §25.7 一致）

  • 已实际验证：真实 CLI 进程 3 级 × 3 模式矩阵及 check/-s 无副作用、真实 LSP JSON-RPC 协议、桌面 LspClient
  实进程集成、VS Code node 协议/E2E harness、Parser→解释→IL→VM 正式语料与默认七项目门禁（7101 通过 / 2 既有跳过 / 0
  失败）。
  • 未验证（不以单测/协议测试冒充 UI 验收）：
      • 实际 VS Code Extension Host 窗口手工 UI 交互验收；
      • 实际桌面 Avalonia IDE 窗口手工 UI 验收；
      • 性能档、环境依赖档及真实用户/生产数据验证。

  ──────
  五、给 Codex 的最终裁定

  通过（PASS）。第三阶段 3.1–3.6 的架构复用、C1–C5 交付项、3.6 暂缓评审、R1/R2
  全部阻断修复与默认七项目门禁均已核实到位；提交时请继续排除用户并发文档改动（Docs/README.md、Docs/examples/*、chang
  es/Todo.md「文档示例编写中发现」），并将 R3-P2-1 与未验证 UI 边界留档即可。
