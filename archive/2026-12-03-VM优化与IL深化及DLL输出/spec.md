# Spec: VM 性能优化、IL 深化利用与 CLI DLL 输出

日期：2026-12-03
对应待办：`changes/Todo.md` 第三节（3.1、3.2、3.3）

## 1. 背景与目标

完成 `Todo.md` 第三节的全部 11 项工作，系统性提升 VM 执行效率、增强 IL 模式原生执行覆盖与易用性，并基于 .NET 10 `PersistedAssemblyBuilder` 落地标准 CLI `.dll` 编译输出能力。

## 2. 范围与验收标准

### 3.1 VM 模式持续性能优化
- **字节码编译期优化遍**：常量折叠、死代码消除、窥孔优化与局部变量槽位复用；保持跳转目标、异常表与字节码序列化往返 100% 正确。
- **热点特化指令与超级指令**：引入高频循环与比较跳转融合指令（如 `IncLocal`、`DecLocal`、比较+条件跳转融合指令等），在 `ExecuteFrameLoop` 主循环内联分发。
- **成员与调用内联缓存（Inline Cache）**：为对象字段读写（含槽位索引化）、类方法分派、全局函数与内建实例方法调用引入单态/多态缓存，消除热路径字典/LINQ/反射开销。
- **分配与边界热点治理**：排查并消除热路径残余分配；补充对象成员/方法/循环基准与冒烟用例，并按实测 5~10 倍收紧 `VMPerformanceSmokeTests` 阈值。

### 3.2 更加充分使用 IL 模式
- **减少 IL 运行期回退与桥接开销**：为 `Match` 常见模式提供原生 IL 编译；为常用集合方法提供轻量化静态 Helper 减少 `IlValueBridge` 包装开销；支持常见扩展方法原生 IL 编译与装饰器轻量转发。
- **提升 IL 模式可用性与类型推断覆盖**：支持 Lambda 反向目标类型推断、集合字面量同质元素类型推断、异步函数消费 `TypeInferenceEngine` 推断结果，减少手写类型注解。
- **扩大 IL 后端在工具链与项目工作流中的使用**：增强 `-il --disasm`（支持全方法与筛选反汇编）、改善 IL 编译错误诊断与 `--perf` 报告，并在 `run` 命令中支持 `--mode il`。

### 3.3 IL 模式支持生成 CLI DLL
- **持久化程序集发射架构**：基于 .NET 10 `PersistedAssemblyBuilder` 实现静态持久化编译后端，与现有 `DynamicMethod` 路径共享核心 IL 生成逻辑。
- **解耦运行期内存状态与运行时依赖打包**：持久化模式下顶层全局变量使用静态字段、闭包使用静态方法/显示类委托、状态机发射至同一程序集、标准库直接静态调用，脱离 `RuntimeGlobals`/`CompiledDelegateRegistry` 等内存状态；自动生成 `.runtimeconfig.json` / `.deps.json` 并可复制运行时依赖。
- **CLI 编译输出命令与产物规范**：在 `Old8Lang.App` 新增 `build-dll`（别名 `-dll`）命令，支持输出路径、程序集名、`exe`/`lib` 模式、命名空间/入口类名与依赖生成选项，同步更新 `Docs/CLI_GUIDE.md` 与 `Docs/CHANGELOG.md`。
- **CLI DLL 端到端验证与测试**：覆盖 `AssemblyLoadContext` 独立加载执行、独立 `dotnet <out>.dll` 运行、标准库调用及 C# 引用 Old8Lang 生成 DLL 的跨语言互操作测试。

## 3. 明确不做的部分

- 不处理 `Todo.md` 第五节的独立遗留项（按硬规则 6 保持任务聚焦）。
- 不破坏现有程序集分层约束（`Runtime` 不引用后端、三后端互不引用、`Architecture` 测试必须通过）。
- 不破坏现有 `-f` / `-il` / `-vm` 语义与字节码 `.o8b` 序列化兼容性。
