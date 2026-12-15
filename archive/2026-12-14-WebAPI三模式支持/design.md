# 技术设计

[范围](spec.md) · [阶段](plan.md) · [验证](test.md)

## 1. 现状与决策依据

| 已核查位置 | 现状及影响 |
|---|---|
| libs/Old8Lang.NetLib/WebApiHttpServer.cs | RegisterRoute 已接收快照到快照的函数。网络任务完成路由查找、读体和入队，Run 在调用线程消费。保持此边界 |
| Old8Lang.Modules.Official/OfficialModules.cs、WebApiServerBinding.cs | NormalClass 导出 WebApiServer。Register 只接受 FuncLangValue，随后读取 CurrentNativeCallManager。两种新模式都在这里被拒绝 |
| Old8Lang.Runtime/InstanceMethods/Core/IlValueBridge.cs | InvokeFunctionValue 可直接调用 Delegate 和内部包装的 IlDelegateFuncLangValue。后者继承 FuncLangValue，其 Run 会建立解释 Visitor 求值实参，分支顺序很重要 |
| Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.ReflectionAndTasks.cs | 本次 VM 堆栈命中 InvokeTypeMethod 的 method.Invoke。object 形参会保留原值。先观测实际类型，避免只改 NativeAnyLangValue.Dot 分支 |
| Old8Lang.Runtime/Bytecode/Core/{VMContext,IVirtualMachine}.cs | 当前线程已有 CurrentVM 与 CallFunctionObject。ClosureValue 和 FunctionMetadata 也在 Runtime，可只依赖现有契约 |
| Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs | CallFunctionObject 的闭包调用未传 ConstantPool，返回时按 Stack.Count > 0 弹栈。嵌套调用需验证模块常量和调用者栈基线 |
| apps/Old8Lang.App/Commands/ | FromFileCommand 加载项目环境。RunCommand 支持显式 -vm 脚本，但单文件默认选择只检查 IsIlRuntime。显式运行与项目默认分派分开验证 |

结论来自 [基线](test.md)。后端实参的具体 CLR 类型、请求成员派发和回调返回值尚未越过注册点实测，以下为拟采用的设计。

## 2. 调用链与边界

注册时由 Official 将 handler 绑定一次，得到只接收 WebApiRequest 的同步调用对象。请求到来时由 NetLib 拿到快照，在 Run 线程新建请求，调用绑定对象，将结果规范化后交回现有 ConvertLangValueToResponse。异常也在这一层转换。NetLib 不认识语言函数，后端不识别 WebAPI 类型名、方法名或路由。Hosting 仍为唯一装配入口。

优先采用 Official 私有适配器和 Runtime 既有能力。无需引入三套服务器、公共插件注册表、进程全局 handler 表、动态源码生成或每请求新 VM。若第二个模块确有复用需求，再把无 HTTP 依赖的部分下沉。禁止 Official 引用具体 VM/Compiler/Interpreter 程序集。

### 建议代码轮廓

目标 net10.0，MSBuild 求值 C# 14.0。使用主构造函数、集合表达式、模式匹配、可空引用类型和原始字符串。保持项目默认语言版本，不切 preview。下例只表达边界，Bind 和结果转换的校验见后文。

```csharp
private sealed class BoundHandler(Func<WebApiRequest, LangValueType?> invoke)
{
    public LangValueType? Invoke(WebApiRequest request) => invoke(request);
}

private void Register(string method, string path, object handler)
{
    var bound = Bind(handler);
    _server.RegisterRoute(method, path, snapshot => InvokeLangHandler(bound, snapshot));
}
```

若最终没有额外状态或校验，直接使用 Func 即可。测试参数用集合表达式，快照沿用已有 record，单行条件保持大括号。避免 C# dynamic 和按字符串判断内部类型。

## 3. 注册与执行

### 3.1 函数辨识

1. 在实际反射入口用调试器或测试替身记录 handler 的运行期类型、参数个数、CurrentVM 是否存在和 manager 来源，不记录请求内容。覆盖 lambda、具名、闭包及导入函数。只解包已确认的语言包装。
2. IL 优先识别原始 Delegate 和 IL 包装。若现有公开接口不足，在 IlValueBridge 内增加 TryGetDelegate(object? value, [NotNullWhen(true)] out Delegate? function)，由 Runtime 自行匹配内部包装，避免泄露内部类。检查委托类型的 Invoke 签名，闭包隐藏环境不参与元数计算。
3. VM 仅接收确认属于语言的 ClosureValue / FunctionMetadata，注册时捕获当前 IVirtualMachine，缺失时在注册点失败。禁止把任意整数解释为函数索引。若具体路径会丢失函数归属，先在 VM 的原生调用边界保留携带来源的函数值。
4. 普通 FuncLangValue 沿用解释路径。检查可接受一个请求实参的能力，保留已有默认参数等兼容行为。非函数、明确不兼容签名、异步或生成器给出可定位的错误。避免为兼容新增 object/Delegate 两个竞争重载。
5. 先绑定再提交路由。注册失败不保留半条路由，沿用 NetLib 对重复和冻结的校验。绑定状态由服务器实例持有，禁止静态缓存引用宿主。Stop 后若允许重启须保留路由，最终释放时解除所有外部订阅。

### 3.2 解释路径

捕获注册现场，保留 NativeAnyLangValue(request) 和 handler.Run(manager, [requestValue])。保存 IsReturn、Result，在 finally 恢复。验证异常及嵌套调用不会遗留控制状态。当前无 manager 时的裸构造需审查，优先沿用定义环境及其 StandardLibraryCatalog，确无宿主的临时作用域显式使用 Empty，无法恢复必要上下文时明确失败。

### 3.3 IL 路径

直接调用 IlValueBridge.InvokeDelegate(function, [request]) 或 InvokeFunctionValue，传原生请求对象。保留委托 Target 和编译时闭包，执行期间 Run 的外层编译上下文仍存活。Verify 的首个用例为无捕获常量返回，其次导入函数、计数和停止。若 object 接收者的 Json 或只读属性失败，在 Compiler 的 DotOperatorILHelper 及实际命中的动态成员辅助函数补通用 CLR 实例派发，复用现有异常解包。避免给路由名增加 IL 特判。

### 3.4 VM 路径

在拥有者线程调用已捕获的 vm.CallFunctionObject(handler, [request])。以 Helpers.StaticClasses 的 InvokeCallable 为参照，闭包传 Function、CapturedVariables 和 ConstantPool，具名导入函数核对定义模块的常量池。禁止转到工作 VM，避免丢失全局与可写捕获。

- 调用前记录操作数栈深度、调用帧基线与当前 VM。复用已有帧异常展开，正常返回只消费本次调用产生的值，无返回值不能弹出调用者的操作数。
- 异常时先执行语言原有 catch/finally/defer 语义，清理本次调用残留，恢复 CurrentVM、栈及帧。不清空整个 VM，不回滚用户对捕获变量的合法写入。发现栈低于基线应报告内部错误，不静默补 null。
- 先写带栈哨兵的回归测试。若公共 CallFunctionObject 的其他调用方依赖不同语义，提取共享核心并明确返回约定，回归 TestRunner、集合回调和跨模块闭包。只在证实缺口后修改共享逻辑。

## 4. 请求、响应与错误

- Request 仅提供 Method、Path、ContentType、Body 和 Json()。保留原始 BodyText，解析使用现有 System.Text.Json。验证 application/json、带参数及 +json，非 JSON 为 415，空体、非法、非对象和超过现有限深为 400。核对深度异常也能经包装传递。
- Json() 返回的 CLR 字典和嵌套列表须能在语言内取键、下标、修改、再次序列化。若 VM 反射直接返回 CLR 容器导致下标失败，复用 VM 已有值转换，并分别测空对象、空数组与 null。
- 解释结果保留 LangValueType。IL/VM 结果先判 null、既有语言值及已支持的原生标量和容器。复用 IlValueBridge.Wrap 前核实容器形态。其 long 转 int、通用 IEnumerable 枚举以及递归先于响应限深等行为有风险。对超范围数字、未知对象和过深图禁止静默截断或无限枚举。必要时在 Official 扩展受限的直接遍历，统一深度计数和引用路径集合，在递归前检查深度，不对不可信对象直接 Serialize。
- 顶层字符串为 UTF-8 文本，null/void 为 204，字典、列表、数组、布尔和有限数字为 JSON。沿用字符与字典键转换。共享子树可重复出现，当前递归路径再次遇到相同引用才算环。NaN、Infinity、循环、超过深度 32、不可支持值均为通用 500。
- 沿用 WebApiHttpStatusException 和 InnerException 查找。LastHttpError 仅属于当前请求，验证脚本捕获 Json 错误后主动返回时不被旧错误覆盖。其他异常统一隐藏栈与内部信息，记录诊断仅在宿主侧。404、405 与 Allow、413、503 仍由 NetLib 处理。
- Ctrl+C 与 Stop 只触发停机，不能在信号线程执行语言代码或等待自身。运行中请求、排队请求、监听失败、重复停止、退出后重绑均要检查。保留 finally 解除 Console.CancelKeyPress，避免多次运行重复订阅。

## 5. CLI 与模板

从 FromFileCommand 提取项目根发现和 EnvironmentManager 加载逻辑，供 CompilerCommand、VMCommand 的源码执行入口共用。以入口绝对路径找项目，按 [环境指南](../../Docs/ENVIRONMENT_GUIDE.md#环境变量加载优先级) 合并通用文件、环境文件、项目环境段、系统变量。先快照进程原值，命令退出及异常时恢复。避免把模板端口硬编码进 CLI，避免污染后续项目。无项目执行、纯编译和程序参数透传保持兼容。显式模式优先，--env 选择配置，不得把 -il/-vm 改回解释。核查参数分隔符和已有选项冲突。

| 文件 | 拟改动 |
|---|---|
| templates/webapi/content/o8package.json | 保留 start/dev/prod 和默认 interpreter，增加 start-il、start-vm 分别直达 -il/-vm src/main.old8。按同一约定补 dev-il、dev-vm、prod-il、prod-vm，显式传 --env |
| templates/webapi/o8template.json | 更新 runtimeRequirement，test-il/test-vm 与 test 均由 tests 控制。先验证脚本名称、渲染器与帮助快照 |
| content/src/main.old8、src/services/hello.old8 | 移除过时注释，保留一套源码。新模板可在验证后补 request: object、字典返回注解，旧版本无注解仍须通过 |
| content/README.md、fragments/testing.md、requests.http | 列出启动、测试、端口覆盖、停止及串行限制。逐条核对示例请求地址和端口占位 |
| RunCommand.cs | 将两处 IsIlRuntime 判断改为同一默认模式解析，覆盖 vm/bytecode，保留已有 il/compiler 和未知值处理。测试项目 runtime=vm 时 run start 与 run test 真正执行 VM，显式标志始终优先。回归 console/library |

不要求新增模板参数。旧项目没有新增脚本，可执行 old8lang -il src/main.old8 或 old8lang -vm src/main.old8，测试同理。脚本名属于建议，发布前与现有模板命名规范复核。
