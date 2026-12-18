# 第三阶段最终全量复审 R4

Codex 直接安排 agy 对第三阶段完整最终 diff 独立只读复审，结论通过，零阻断。实际窗口 UI 未验证。

独立只读复审报告：OLD8-S3-31-36-REVIEW-04（第三阶段 3.1–3.6 最终全量复审）
  • 审核对象：/Users/luckyfish/Documents/Project/RiderProjects/Old8Lang 本地 master 相对 HEAD
  1f30de1ffe78eb9506f4c7fbefa0de9f73dbd8c3 的第三阶段 3.1–3.6 完整最终差异（79 个已跟踪修改文件 + 全部 Stage 3
  新增未跟踪文件）。
  • 排除范围：已排除用户并发文档改动（Docs/README.md、Docs/examples/*、changes/Todo.
  md「文档示例编写中发现」）；严格只读，未修改任何仓库文件，未进入第四阶段/VM 独立提速/IDE 独立方案。
  • 最终结论：通过（PASS，0 阻断问题）。R3 高阶函数类型证据流已在 Runtime 共享契约与 Interpreter / IL / VM
  三后端完整贯通，全阶段 3.1–3.6（C1–C5 + 3.6 评审）与 R1/R2/R3 全部修复均复验通过、无回归。
  ──────
  一、R3 高阶函数类型证据流与三后端复验结果

   复验项                      │ 实测证据与源码依据
  ─────────────────────────────┼────────────────────────────────────────────────────────────────────────────────────
   ForwardDirect / ForwardWrap │ 全部通过。正式语料
   / ForwardTwice /            │ tests/TestFiles/Conformance/stage_3/c1_forwarded_function_types.old8 在 check --
   ForwardWrapTwice / ApplyFn  │ type-check strict 退出 0；补充跨 record 链式双层包装反例 ForwardWrapTwice(users,
   / ApplyWrap / UseLocal      │ (u) -> UserDto(u.id, u.name), (d) -> d.label) 与 ForwardDirect/ForwardWrap（record
                               │ User）在 check、-f、-il、-vm 四入口均退出 0、输出一致（["Alice", "Bob"] /
                               │ ["Alice"]）。
   多参函数转发与同名遮蔽隔离  │ 通过。ForwardCombine<A, B, C>(10, 20, (x, y) -> x + y) 三端均输出
                               │ 30（EXIT=0）；外层全局 fn:function<int, int> 被形参 fn:function<string, string>
                               │ 遮蔽时（BytecodeCompiler.cs:2210-2213, 2489-2492, 3430-3441），三端均输出
                               │ ["hi!"]（EXIT=0），无父作用域穿透污染。
   函数值签名绑定与浅克隆隔离  │ 通过。Old8Lang.Runtime/AST/Expression/Value/Functions/FuncLangValue.Main.cs:126-15
                               │ 9 通过 WithDeclaredFunctionType 浅克隆闭包绑定
                               │ DeclaredFunctionType（不修改原闭包、保留捕获环境）；Old8Lang.Runtime/TypeSystem/Ty
                               │ peChecker.cs:650-715 与
                               │ Old8Lang.Interpreter/Visitors/InterpreterVisitor.Statements.cs:774 /
                               │ Old8Lang.Runtime/AST/Expression/Value/Functions/FuncLangValue.Parameters.cs:170-17
                               │ 3
                               │ 写回绑定结果；IL（Old8Lang.Runtime/AST/Visitor/TypeInferenceVisitor.ExpressionsAnd
                               │ Values.cs:1467-1510、Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValu
                               │ es.cs:1829-1918）与
                               │ VM（Old8Lang.VirtualMachine/Bytecode/BytecodeCompiler.cs:1937-1960）一致读取声明签
                               │ 名。
   无证据保守退路 &            │ 通过。无注解局部闭包 echo <- (x) -> x 传入 Forward({1, 2}, echo) 在 -f/-il/-vm
   identity(add) 旧拒绝不回归  │ 均保守拒绝（EXIT=1，不猜测）；裸具名函数 identity(add) 在 -f 仍明确拒绝（EXIT=1:
                               │ 无法推断泛型函数 'identity'），未破坏既有 Dynamic 行为。
  ──────
  二、全阶段 3.1–3.6 最终综合核对

  •
  架构与复用：RuntimeSemanticBridge、SemanticSymbolIdentity、StaticReadOnlySnapshotBuilder、StaticModeCompatibility
  、FunctionTypeDescription、GenericTypeInference、TypeConstraintCollector/TypeConstraintSolver/TypeUnifier 与 3.0
  ReadOnlySemanticModelBuilder 一致贯通；Old8Lang.Core/ 0 改动，无新增关键字/Token。
  • C1–C5 与 3.6：
      • C1：显式/省略 Lambda 注解、参数顺序（先非 Lambda 后
      Lambda）、集合/嵌套/空集合元数据、高阶函数转发、重载试用与纯互递归 O8-TYPE-003 均在三模式与 check 一致。
      • C2：const 只读绑定、while 退出、try/catch/finally 异常边、延后闭包调用、await 与安全访问修复均有效。
      • C3：枚举开放域、限定成员 QuickFix（含 CRLF/字符串注释内 {} 与 ValidateQuickFix
      全诊断复验）、跨枚举前缀隔离、枚举常量 if 守卫三模式一致、无守卫后重复带守卫不可达 O8-UNR-
      001、模块摘要缓存真实命中/失效与 LSP 未保存模块提供者均到位。
      • C4：3 级 × 3 模式矩阵、配置优先级与冲突诊断、旧 --no-type-check 映射、项目/导入文件隔离、CLI check --target
      与 LSP 共享 O8-MODE-001、check/-s 无执行副作用、缺参显式报错均到位。
      • C5：复用既有补全/悬停/签名/内联提示/代码操作/重命名处理器与版本化撤销/只读过期保护。
      • 3.6：仅收益评审暂缓，无未授权新语法。
  • 门禁与清单：最终默认七项目门禁 20261218T052015Z-c91efd39 退出 0（7107 通过 / 2 既有跳过 / 0 失败，Release 0 警告
  0 错误）；manifest.json、resource-index.json、scenario-catalog.json、CHANGELOG.md 均干净无夹带。
  ──────
  三、未验证项与产品待决项（与 test.md §26.6 一致）

  • 未验证 UI（不以协议/进程测试冒充实际 UI）：
      • 实际 VS Code Extension Host 窗口手工 UI 交互验收；
      • 实际桌面 Avalonia IDE 窗口手工 UI 验收；
      • 性能档、环境依赖档及真实用户/生产数据验证。
  • 已登记产品待决项（未越权改义）：
      • Gui 模块 InterpreterOnly: false 与 StaticInterpreterOnly: true 双标志口径（保持运行期不扩大拒绝、CLI/LSP
      静态一致）；
      • 枚举未声明数值跨模式既有差异；
      • Lambda 简写 u => expr 保持暂缓。

  ──────
  四、给 Codex 的最终裁定

  通过（PASS）。第三阶段 3.1–3.6 完整最终差异不存在阻断问题，可按既定排除清单（排除用户
  Docs/README.md、Docs/examples/* 与 changes/Todo.md「文档示例编写中发现」）进入收口/提交。
