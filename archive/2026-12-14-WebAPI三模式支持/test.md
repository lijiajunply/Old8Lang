# 验证记录与验收矩阵

## 2026-12-14 方案基线

本轮只做现状诊断，未实现适配。SDK 11.0.100，目标 net10.0。以下命令从仓库根开始，端口为实测临时值。复跑时选择空闲端口，每条启动命令独立执行并在下一条前结束进程。

```bash
dotnet msbuild Old8Lang.Compiler -getProperty:LangVersion
dotnet build apps/Old8Lang.App --no-restore -v:q
app="$PWD/apps/Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll"
cd "$(mktemp -d)"
dotnet "$app" new webapi -n Probe --tests --port 18746
cd Probe
dotnet "$app" -s src/main.old8
dotnet "$app" -f src/main.old8
dotnet "$app" -il src/main.old8
dotnet "$app" -vm src/main.old8
for mode in -s -f -il -vm; do
  dotnet "$app" "$mode" tests/test_main.old8
done
```

| 操作 | 实测 |
|---|---|
| 查询与构建 | LangVersion 14.0，App 构建成功，0 警告 0 错误 |
| 入口 | 语法检查退出 0。解释模式输出 listening on http://127.0.0.1:18746 后由探针 3 秒超时结束，未发送 HTTP 请求，未验证优雅退出 |
| IL | 编译成功，执行退出 1，INVALID_OPERATION_ERROR，src/main.old8(17:4) 第一条 Get 注册拒绝 handler |
| VM | 退出 1，ArgumentException，WebApiServerBinding.cs:224，调用栈含 InvokeTypeMethod 和 WebApiServer.Get |
| 可选测试 | 语法检查退出 0，-f、-il、-vm 各 3 通过、0 失败，退出 0 |
| 系统变量 | OLD8_WEB_PORT=65536 分别执行 -il、-vm，均报端口越界 |
| 文件变量 | 仅在临时生成项目把 .old8env 改成 OLD8_WEB_PORT=65536，env -u OLD8_WEB_PORT 分别执行 -f、-il、-vm。解释报越界，IL/VM 仍到达注册失败点 |

后两项分开执行。入口内置的端口回退会掩盖文件加载缺失，因此后续必须让文件值区别于生成值。上述诊断没有证明后续路由可用。以下用例和全量门禁均待实施后执行。

## 验收矩阵

每项按解析、解释、IL、VM 的顺序验证。共享同一套预期，启动与请求均设超时。HTTP 项检查真实响应，不依赖日志文本判定成功。

| ID | 输入与步骤 | 预期 |
|---|---|---|
| A01 | 默认生成、指定 --port、--tests 开关、0/65536 | 合法时文件及脚本完整，非法时无半成品。帮助与实际一致 |
| A02 | 旧模板和新模板运行测试，另在临时副本改坏一个断言 | 3/3 通过，故意失败时失败数非零且进程非零。无测试时不生成测试脚本 |
| A03 | 同一项目依次运行直接模式、start 系列、dev/prod 系列、test 系列；改项目默认 runtime | 回调命中目标后端，-c 等同 -il。记录后端入口计数或调用跟踪，拒绝静默解释回退 |
| A04 | 生成值、通用文件、环境文件、项目环境段、系统变量依次赋不同端口，逐级移除 | 每次只在最高优先级端口就绪。无配置或空值走入口回退。非数字、越界、占用均无异常残留监听 |
| H01 | GET / | 200，text/plain，UTF-8，正文精确等于 Hello, Old8Lang! |
| H02 | GET /health 与 /api/hello | 200，application/json，分别为 {"status":"ok"} 和 {"message":"Hello, Old8Lang!"} |
| H03 | POST /api/echo，含中文、转义、整型、小数、布尔、null、嵌套对象和数组 | 200，按 JSON 结构比对，保持数组顺序和类型。分别测试 application/json、charset 参数和 +json |
| H04 | 独立路由返回请求四属性，读取 Json 字典、修改键再返回 | 逐字段匹配本次请求，二次请求无上次数据。不对外暴露监听器或宿主 |
| H05 | 空白、损坏 JSON、数组或标量根、深度边界和超限；缺失或错误媒体类型 | 前四类非法输入 400，媒体类型错误 415。校验 error 字段，紧接合法请求成功 |
| H06 | 未知路径、对仅 GET 的路径 POST、同一路径分别注册 GET/POST | 404、405 且 Allow 正确、分别命中对应处理器 |
| H07 | 以字节计恰好 1 MiB 和超出 1 字节的合法 JSON，固定长度和分块发送 | 上限内正常，超限 413，未进入脚本 |
| H08 | 返回 null、void、字符串、数字、布尔、列表、数组、字典、共享子树 | 204 空体、文本或 JSON 对应正确，重复引用无环可序列化 |
| H09 | 主动 throw、环、超深、非有限数和不支持对象，随后 GET /health | 500 通用错误，不泄露内部异常，后续 200。额外检查脚本捕获 Json 错误后主动返回 |
| B01 | 路由计数 → 抛错 → 计数，两个服务器分别运行，导入闭包引用模块专有常量 | 计数依次 1、2，实例与宿主互不串值，命中定义模块常量 |
| B02 | 具名函数、捕获 lambda、错误类型、错误签名、重复注册、运行期再注册 | 合法值调用一次，不合法值定位到注册点，冻结后原路由保持可用 |
| B03 | VM 栈保留哨兵，分别调用返回值、无返回、异常和嵌套回调 | 栈深、帧、CurrentVM 恢复，哨兵不变。IL 与解释检查各自上下文恢复 |
| L01 | 小队列，用同步信号阻塞首个处理器，填满后再请求，解除阻塞 | 超额请求 503，已接收请求依次完成，语言回调只在拥有者线程执行 |
| L02 | 回调中 Stop、外部停止、重复 Stop、Ctrl+C、Dispose、同端口重启 | 无死锁、未处理队列按现有语义完成，进程退出、端口可重绑。区分信号停机与测试强杀 |

## 测试落点与命令

- Libraries 的 Net/WebApiHttpServerTests 继续验证传输行为。Integration 的 ProjectSystem/WebApiTemplateEndToEndTests 扩展进程矩阵。每例独立临时项目，端口由 FindAvailableLoopbackPort 选择，遇端口竞争仅在确认监听冲突后有限重试。异步读取 stdout/stderr，探活轮询 /health，finally 终止残留进程树并清理目录。强杀仅用于清场。
- Backends 覆盖 IL、VM 私有机制。Conformance 覆盖无需联网的跨模式语义，负例校验阶段、错误码和行号。共享 .old8 放 tests/TestFiles/Conformance 并登记 manifest.json 的入口和资源。单后端用例放 tests/TestFiles/Backends 对应子目录。注释用 //，输出用 PrintLine，预期失败的文件末行写 error。
- 检查 tests/Catalog/api-catalog.json（本次未搜到 WebApiServer），核对生成来源和覆盖规则，补适用条目及 modeExpectation。对并发和耗时断言标记 Performance，避免依赖固定 Sleep。默认档保留普通功能验收。

```bash
dotnet build Old8Lang.slnx
dotnet test tests/Old8Lang.Tests.Libraries/Old8Lang.Tests.Libraries.csproj --filter "FullyQualifiedName~WebApiHttpServerTests"
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~WebApiTemplateEndToEndTests"
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
python3 tests/Tools/run_tests.py --profile performance --gate strict
```

实施后按阶段补充命令、配置、发现数、通过数、失败项和结论。未发现用例或跳过不能写成通过。无关故障单独登记 changes/Todo.md。

## 2026-12-14 实施结果

配置：SDK 11.0.100，目标 net10.0（LangVersion 14.0）。以下结果均为本轮修改后的实测记录，不把基线失败、跳过用例或未发现用例计为通过。

### 定向与分阶段验证

| 命令 | 结果 |
|---|---|
| `dotnet build Old8Lang.slnx --nologo -v:q` | 构建成功，0 警告 0 错误 |
| `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --no-build --nologo` | 通过 1044，失败 0，跳过 0，总计 1044 |
| `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --no-build --nologo` | 通过 2489，失败 0，跳过 2，总计 2491；2 项跳过为既有深递归/无限递归 StackOverflow 用例，不计入通过 |
| `dotnet test tests/Old8Lang.Tests.Libraries/Old8Lang.Tests.Libraries.csproj --filter "FullyQualifiedName~WebApiHttpServerTests"`（修复停机竞态前连续 10 次） | 每次通过 7，失败 0，跳过 0，总计 7（累计 70 次通过） |
| `dotnet test tests/Old8Lang.Tests.Libraries/Old8Lang.Tests.Libraries.csproj --filter "FullyQualifiedName~WebApiHttpServerTests"`（修复停机排空后） | 通过 7，失败 0，跳过 0，总计 7 |
| 默认门禁首轮 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | 通过 6 个项目；Libraries 150 通过、1 失败、0 跳过（总计 151），失败项 `ExternalStop_DrainsQueuedRequestsWith503_RepeatedStop_Dispose_AndPortRebind`；其余项目失败 0（Backends 2 项既有跳过） |
| 修复后 4 个进程并行各跑 20 次完整 Libraries（共 80 次） | 80 次完整运行全部通过，每次 151 通过、0 失败、0 跳过 |
| 修复后默认门禁 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | 全部通过：Parser 1093/1093、Conformance 1044/1044、Runtime 285/285、Backends 2489 通过（2 跳过）/2491、Libraries 151/151、LanguageServer 563/563、Integration 296/296；失败 0，基础设施错误 0 |
| 性能门禁 `python3 tests/Tools/run_tests.py --profile performance --gate strict` | 退出码 0，失败 0；Parser 4/4、Conformance 9/9、Runtime 34/34、Backends 164/164、LanguageServer 3/3。Libraries 与 Integration 未发现 Performance/PerformanceSmoke 用例（total 0），记为 emptyProjects，不计为通过；本轮未新增性能基准用例 |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~WebApi\|FullyQualifiedName~Old8Lang.Tests.Architecture"` | 通过 92，失败 0，跳过 0，总计 92 |
| `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --no-build --nologo --filter "FullyQualifiedName~ApiWebApiServerConformanceTests"` | 通过 1，失败 0，跳过 0，总计 1 |
| `dotnet build Old8Lang.slnx --configuration Release --nologo -v:q` | 构建成功，0 警告 0 错误 |
| `python3 tests/Tools/refresh_resource_index.py --check` | 资源索引校验通过：1251 个文件 |
| `python3 tests/Tools/check_layout.py` | 布局检查通过 |
| `OLD8_APP_DLL="$PWD/apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll" bash tests/TestFiles/Conformance/run_conformance_tests.sh` | 阶段判定自检 9 项通过；契约向量 6 条；6 个共享文件契约 × 3 模式共 18 次执行全部 PASS，0 失败 |

### 本轮发现并修复的问题

- IL 注册拒绝路径原先错误码/行号与解释器不一致：新增 `HostArgumentException` / `HostInvalidOperationException` 作为宿主绑定校验标记，只在这两个标记上做 `ARGUMENT_ERROR` / `INVALID_OPERATION_ERROR` 转换，并保留语句位置；通用 `ArgumentException` / `InvalidOperationException` 语义不变，回归 `API-INS-V006-N1`（`Sqrt(-4)` 仍为 `INVALID_OPERATION_ERROR`）。
- VM 原生调用边界对绑定校验异常抛裸 `ArgumentException`：反射调用仅对上述宿主标记转成带位置的 `ArgumentError` / `InvalidOperationError`，其余异常恢复原抛出语义。
- `WebApiHttpServer.Stop()` 取消信号可能打断正在读取请求体的连接，原外层 catch 返回 500：补充已请求取消时的 503 Service Unavailable 响应，并保留其他异常通用 500；`WebApiHttpServerTests` 连续 10 次全部通过。
- 默认门禁首轮复现了 `ExternalStop_DrainsQueuedRequestsWith503_RepeatedStop_Dispose_AndPortRebind` 的间歇失败（8 个突发请求中多个返回空体、无 Content-Type 的 `200 OK` chunked，`queuedExecuted=0`）。根因是停止时 `AcceptLoopAsync` 通过 `WaitAsync(ct)` 取消并退出，已经进入托管 `HttpListener` 队列但尚未取出的上下文被遗弃，随后 `listener.Close()` 由托管实现自动回出默认空体 200。修复为停止后不丢弃已到达上下文：接受循环切换到排空模式继续取出上下文并走统一 503 路径（空闲窗口 100 ms、总上限 1 s），请求处理在路由解析后、读体前检查停止状态直接返回 503，排空后再关闭监听器与释放端口。4 进程并行 80 次完整 Libraries 回归全部通过。
- 解释器回调恢复 `IsReturn` / `Result`，VM 回调恢复 `CurrentVM`、栈基线与帧基线并保持定义模块常量池；IL 委托闭包保持捕获状态。相关回归见 Backends 三个上下文测试。
- 解释器模块加载既有 `Assembly.LoadFile` 副本问题与本次无关，已登记到 `changes/Todo.md`，本次未改加载机制。

## 验收结论

- A01–A04：`WebApiTemplateEndToEndTests` 覆盖模板生成与帮助、合法/非法端口、带/不带测试、新旧模板业务测试与故意失败、三种模式直接入口与全部脚本分派（含 `-c` 与修改项目默认 runtime）、三模式环境优先级与回退、非法/占用端口无残留；默认门禁 Integration 296/296 通过。
- H01–H09、B01–B02：`WebApiCrossModeContractTests` 在 `-f`/`-il`/`-vm` 下逐模式验证真实 HTTP 响应、请求对象安全表面、JSON/媒体类型与深度/循环/异常恢复、响应形态、双实例隔离与模块常量、注册校验与定位；`WebApiHttpServerTests` 补充传输层 404/405/413/500/503、1 MiB 边界与重启；全部在默认门禁通过。
- B03：`WebApiIlContextTests`、`WebApiInterpreterContextTests`、`WebApiVmContextRegressionTests` 验证 IL 闭包/外层上下文、解释器 `IsReturn`/`Result` 恢复、VM 栈哨兵/帧基线与 `CurrentVM` 恢复；默认门禁 Backends 通过。
- L01–L02：`WebApiHttpServerTests` 覆盖有界队列 503、拥有者线程串行执行、回调内停止、外部停止排空 503、重复停止/Dispose、端口重绑；`WebApiCliHarness` 覆盖 Ctrl+C 停机与残留进程清理；默认门禁 Libraries 151/151 通过。
- 契约与文档：Conformance 共享文件契约与 `ApiWebApiServerConformanceTests` 通过（Conformance 1044/1044）；api-catalog 含 API-MOD-305..309；Architecture 边界测试通过；API_REFERENCE、MODE_SUPPORT、CLI_GUIDE、ENVIRONMENT_GUIDE 与 CHANGELOG 已按实际支持同步；资源索引与布局检查通过。
- 未纳入承诺的限制保持不变：仅同步回调、单进程拥有者线程串行执行、不强制中断回调死循环、不支持异步路由或活跃服务器字节码持久化；旧项目可直接用 `-il`/`-vm` 运行，但没有新增便利脚本。
