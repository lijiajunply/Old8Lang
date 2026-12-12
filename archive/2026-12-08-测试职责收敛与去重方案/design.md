# 测试职责收敛与去重：技术设计

本设计依据 [spec.md](spec.md) 的 D01–D20，总体方向已获用户接受，细化内容与实施实证仍需按计划验证。目录与文件的唯一初始清单见 [file-inventory.json](file-inventory.json)，可读展开见 [file-layout.md](file-layout.md)。这里的目标路径和接口均为待实施设计。

## 1. 结果与职责

最终得到七个可发现测试项目、一个 Shared 普通工具库、一个保留在仓库根的基准可执行项目。测试资源迁至 tests/TestFiles；旧 Old8Lang.Tests 和四套按模式扫描的文件测试在完成替代后退出。

同一行为只维护一份主契约。Parser 验证结构，Conformance 验证可观察行为，Libraries 验证 C# 实现能力，Backends 验证后端机制；两个测试即便源码相似，只要观察目标不同就不自动视为重复。

| 观察目标 | 唯一主归属 | 典型例子 |
|---|---|---|
| Token、AST、分隔符、源位置 | Parser | Add 的右子树是 Multiply |
| 程序返回值、类型、输出、副作用 | Conformance/Language | 三端得到整数 7 |
| 语言调用参数绑定、方法分派 | Conformance/Api | 语言传参后正确绑定库方法 |
| 库算法、编码、协议、资源状态 | Libraries | C# TCP 分段 UTF-8 与半关闭 |
| 共享值、类型推断和转换算法 | Runtime | 约束求解与类型兼容关系 |
| IL 形态、字节码、VM 栈、解释器现场 | Backends | 字节码操作数版本兼容 |
| LSP 文档版本、请求、诊断及协议 | LanguageServer | 编辑后诊断与补全响应 |
| 分层不变量、宿主、CLI 和完整链路 | Integration | CLI 实际退出码、包加载 |
| 时间、分配与长期稳定采样 | Benchmarks | 固定工作负载的 BDN 分布 |

边界场景和历史回归是用例属性，不再作为顶层 Language、EdgeCases、Error 等长期收纳目录。各后端内同名 EdgeCases 也必须按真实断言重新归位。

## 2. 项目依赖

| 项目 | 允许的主要生产依赖 | 禁止的依赖 |
|---|---|---|
| Parser | Core、Syntax | Runtime、三个后端、Hosting、官方模块 |
| Runtime | Core、Syntax、Runtime、Concurrency、Observability、必要模块抽象 | 三个后端、Hosting、官方模块绑定 |
| Libraries | 对应生产库及其固有依赖 | 为执行语言而直接引入后端、Hosting |
| Backends | 三个后端及其基础层；仅需宿主时引用 Hosting/Official | 其他测试程序集、Conformance 内部框架 |
| Conformance | 三后端、Hosting、Official、基础层 | 其他测试程序集 |
| LanguageServer | LSP 和其固有依赖；协议进程作为构建产物 | 其他测试程序集 |
| Integration | 被验收产品、Hosting、Official、ProjectSystem、必要基准工具 | 其他测试程序集 |
| Shared | 首选 BCL；确有必要的纯数据依赖需记录 | 后端、Hosting、官方模块、任何测试程序集、测试 SDK |

所有测试项目可按需引用 Shared；不为少量辅助代码让测试项目互相引用。生产程序集绝不引用 tests 下项目。Backends 同时引用三端只服务测试，不放松生产后端互不引用的规则。

Library 项目可能因库自身已有依赖传递出现其他程序集，P0 必须记录 direct/transitive 区别。依赖门禁检查直接 ProjectReference 与解析后依赖；不能通过 Shared 间接引入被禁止依赖。

tests/Directory.Build.props 显式导入父级 Directory.Build.props，否则建立嵌套文件后 MSBuild 向上查找会停止，可能丢失版本和 nullable 配置。公共测试包通过 TestPackages.props 显式导入七测试项目，Shared 不自动得到 IsTestProject、Test SDK 或 xUnit runner。不在本轮顺便升级测试框架。

## 3. 每个项目的内部设计

### 3.1 Parser

按 Lexing、Preprocessing、Directives、Expressions、Statements、Declarations、Types、ModulesInterop、Documentation、Diagnostics、Ast、Performance 和少量私有 Infrastructure 组织。逐文件职责见 file-layout。

ParserFixture 直接调用 Core 的 Tokenizer 与 Syntax 的 Parser，不经 LangInterpreter。断言节点类型、字段、子树、顺序、标记和位置；Assert.NotNull 只能作前置检查，不能作为完成标准。类型推断算法归 Runtime，语言可观察推断结果归 Conformance。

详细语法负例留 Parser；Conformance 和 CLI 保留少量代表性解析错误，验证真实执行入口的阶段与诊断传播。新建多错误恢复能力不属于本次测试重构；如果当前解析器只报告首个错误，按真实公开契约验证首错，不要求 AI 顺手实现恢复算法。

### 3.2 Conformance

Language 按词法行为、运算符、集合、作用域、控制流、函数、类、类型、模式/查询、异常资源、异步生成器、并发、模块互操作划分。Api 按 Globals、Instances、StaticClasses、Modules 划分；模块再按独立行为拆文件。

Infrastructure 拥有 Case、Adapter、Runner、Comparer、Catalog、Evidence、生成器与缩小器。FrameworkTests 使用可控假适配器测失败路径，少量真实后端用例证明接线。不得把“断言存在”“已登记缺陷数量”等声明 Fact 计为产品行为覆盖。

FileBridge 只将共享 manifest 转成 Case，不复制源码或期望；CLI 子集归 Integration。Combinatorial 分 Directed、Pairwise、Properties。普通回归收集全部模式结果；新增/修改语法使用 Parse→解释→IL→VM 分级门禁。

### 3.3 Runtime

Values、TypeSystem、Binding、Interop、Async、Concurrency、Diagnostics、Observability、Performance 分组。算法测试使用最小值和 fake Runtime 接口，不为方便构造直接启动某后端。原 Diagnostics 中依赖具体解释/VM 调试现场的测试归 Backends，公共数据与评估契约归 Runtime。

### 3.4 Backends

Interpreter、Compiler、VirtualMachine 三个一级目录。语言结果正确性的主契约迁 Conformance；优化结构、状态机、IL 验证、操作数兼容、字节码格式、调试现场和资源生命周期继续留专项。

三个私有夹具分开，原 AstLegacyExtensions 不整包搬入 Shared。若机制测试必须构造 AST，使用对应后端入口，不以调用别的后端 Visitor 作为 oracle。

### 3.5 Libraries

Standard、Net、Database、Serialization、MachineLearning 集中库本身能力。各组内部按业务能力分目录和文件；真实服务测试与 mock 单测可以同目录，靠执行元数据区分。

NetLib 的 InternalsVisibleTo 在迁移期同时保留旧 Old8Lang.Tests 和精确新增的 Old8Lang.Tests.Libraries；旧项目全部退出后再移除旧友元。不把内部成员改 public，不向七个项目全部开放友元。LibraryFixtures 直接操作服务客户端，不启动语言解释器。

### 3.6 LanguageServer

保留现有按 Services、Handlers、Completion、Protocol、Integration、Performance 的领域组织。初始清单逐一列出现有 .cs；P0 审计后将弱断言补强、纯语言语义迁出、重复 LSP 请求用数据行合并。真实协议进程测试仍归 LSP，不因“端到端”名称全部移入 Integration。

### 3.7 Integration

Architecture 验证静态依赖与宿主隔离不变量；Hosting 验证真实宿主链路；Cli 验证参数、流、退出、加载；ProjectSystem 验证离线项目/包/环境；Interop 验证运行时加载接线；BenchmarkTools 验证测量工具本身；TestTooling 验证统一运行器和门禁。

CliFixture 必须显式接收当前 Configuration、TFM、产物路径，禁止优先猜 Debug 再猜 Release。普通集成场景优先离线临时项目，本机 shell/联网包源等依赖单列专项。

## 4. 数据与观察接口

以下为设计字段，不要求机械重写已有可用类型；优先保留现有模型并补足契约。

```text
ConformanceCase
  CaseId / FeatureIds / ApiIds / ScenarioIds
  SourceCode XOR SourceFileReference
  Input / Modes / ExecutionVariant / EnvironmentDependencies
  IndependentExpectation / DocumentedModeOverrides
  Isolation / Timeout / Policy / Seed

ExecutionKey
  runId + sourceRevision + workingTreeFingerprint + catalogVersion
  project + profile + platform + testId/CaseId + ScenarioId + executor/mode + variant

ObservedOutcome
  actualStage + status + typedValue + stdout + stderr
  diagnostic(code/type/line/column) + file/state/evaluationTrace effects
  elapsed + cleanup + rawArtifactReferences
```

每模式独立宿主、AST、变量管理器和资源；不能复用被编译改写的 AST。先逐端对独立预期，再比较应一致的观察。严格区分 int/double、null/void，浮点容差逐用例声明；NaN、负零和无穷单独定义。

stdout 默认仅规范 CRLF/LF，不 Trim、不排序、不删空行。副作用覆盖值、次数和顺序；不能以输出“done”代替状态检查。语言内 Assert 可补充，关键期望由宿主观察，Assert API 自身用 C# 侧期望验证。

## 5. 文件资源与唯一期望

共享程序放 tests/TestFiles/Conformance，manifest 为入口、依赖、模式、期望值/输出/文件/诊断的唯一来源。Integration/cli-manifest 引用同一 programId，增加 CLI 参数、退出码及流契约；引用已有输出期望，不复制成第二份独立真值。

resource-index 登记所有静态资源、入口/依赖角色、owner、引用方和环境。未登记入口不自动执行；未登记文件或悬空资源在门禁失败。模式专项 fixture 只由对应 Backends 使用，不能冒充共享契约。

负例末行继续保留 error。runner 去掉约定标记后执行，保留原始行号，按 manifest 的错误阶段和代码验证；任何非零退出不能自动作为成功负例。崩溃、超时和宿主异常均单独失败。

## 6. 隔离与并行

同名 xUnit Collection 只保护所在程序集，不构成跨项目锁。各需要的程序集定义自己的 Sequential 集合；Conformance 的 Console/IL 全局配置相关用例保留串行，完成状态审计后再放开。

run_tests 为各项目使用独立测试进程，首版默认逐项目调度，避免进程级状态与性能抢占；普通项目未来可在独立进程内有据并行。进程隔离仍需动态端口、唯一 schema/topic、临时目录和独立证据路径。

不可安全中止的死循环、栈溢出、native 崩溃和线程残留放子进程，超时终止进程树，不能只 Task.WhenAny 超时后继续遗留线程。资源创建者登记归属，finally 清理并验证；清理失败单列为设施失败。

## 7. 根辅助文件与初始化

旧 ModuleRegistration 的 ModuleInitializer/InstallAsDefault 不进入 Shared。需要官方模块的项目显式创建隔离宿主；直接库调用、Parser 和底层 Runtime 测试不隐式注册全局模块。

GlobalUsings 在各项目显式维护，删除对 Old8Lang.Tests 根扩展的隐式依赖。Benchmarks 独立审计自身 ModuleRegistration/AstLegacyExtensions，保留性能工作负载语义，不能假定搬测试会自动修正基准初始化。

## 8. 现行仓库规则与切换时点

当前仓库 AGENTS.md 仍将 .old8 模式目录、共享文件清单和现有测试命令列为硬规则。规划不直接改变现行规则；实施迁移时须在相应批次同步更新 AGENTS.md、Docs/TESTING_GUIDE.md、技能及 CI，并在切换前后分别执行适用规则。共享文件负例继续遵守末行 error 约定；涉及新增语法仍严格执行语法→解释→IL→VM。

## 9. 实施约束

保持源仓库现有 .NET 10/xUnit 版本，除拆项目必需外不改生产 API。规则/签名来自 EBNF、语法文档、API_REFERENCE 和实测；既定差异唯一依据 MODE_SUPPORT，发现冲突记录待裁决，不能把当前错误输出录为正确快照。

详细覆盖、门禁、迁移和阶段顺序分别见 [coverage.md](coverage.md)、[execution.md](execution.md)、[migration.md](migration.md)、[plan.md](plan.md)。
