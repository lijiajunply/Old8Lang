# 原生项目模板技术设计

[需求与 CLI 契约](spec.md) · [实施顺序](plan.md) · [验证方法](test.md)

以下文件名、清单字段和服务端 API 均为设计草案。第 1 节列出已有实现，其他章节描述拟议改动。

## 1. 现有实现与复用边界

| 依据 | 已有行为 | 本次处理 |
|---|---|---|
| [InitCommand](../../apps/Old8Lang.App/Commands/InitCommand.cs) | 默认和交互两处拼项目配置，C# 字符串生成文件，测试只打印成功 | 提取共享配置工厂和文件模板，保留交互层 |
| [RunCommand](../../apps/Old8Lang.App/Commands/RunCommand.cs) | 解析项目脚本，脚本命令限制在已知子命令 | 保留 `run start`、`run test`，不引入 shell 脚本执行器 |
| [Program](../../apps/Old8Lang.App/Program.cs) | 命令分派前已查找项目并注册 DSL 插件 | 提前识别模板命令，避免加载所在项目插件 |
| [ProjectConfig](../../Old8Lang.ProjectSystem/ProjectConfig.cs) 和 [EnvironmentManager](../../Old8Lang.ProjectSystem/EnvironmentManager.cs) | 提供项目序列化、环境变量加载、环境示例文件写入 | 用同一模型生成配置，将直接写文件的逻辑改成先生成内容再整体提交 |
| [InstallCommand](../../apps/Old8Lang.App/Commands/InstallCommand.cs) 和 [PackageService](../../apps/Old8Lang.App/Services/PackageService.cs) | 前者要求项目根，后者有解析版本、安装、签名验证等入口 | 复用源配置、版本与签名服务，单独实现用户级模板存储 |
| [CLI 包结构](../../Docs/CLI_GUIDE.md#包结构要求) | 常规包要求元数据和可用入口，签名可单独存放 | 先验证纯模板包能否往返，不假设远程端支持模板类型与签名分发 |
| [API §4.9、§4.11、§6](../../Docs/API_REFERENCE.md) | TemplateEngine 提供 HTML 和配置渲染，Net 导出客户端，已有 Assert 和 TestRunner | 模板生成走项目系统，测试复用语言内置类，服务端需新增 |
| [模式支持矩阵](../../Docs/MODE_SUPPORT.md#支持矩阵) | 简单导入 Net 已支持 | HTTP 回调另行验证，不能由导入成功推断 |

## 2. 分层与命令分派

```text
templates/
  console/                         # o8template.json + content/
  library/
  webapi/
apps/Old8Lang.App/
  Commands/NewCommand.cs           # 参数、帮助和退出码
  Commands/InitCommand.cs          # 兼容交互
  Services/TemplatePackageService.cs
Old8Lang.ProjectSystem/Templates/
  TemplateDescriptor.cs            # 清单和参数模型
  TemplateCatalog.cs               # 汇总内置与用户模板
  TemplateValidator.cs             # 校验清单、路径和选项
  TemplatePlanner.cs               # 计算完整产物
  TemplateWriter.cs                # 暂存、提交与清理
  TemplateStore.cs                 # 用户索引与版本快照
```

- CLI 在解析全局选项后，以实际命令位置识别 `new`。沿用注册表和帮助体系。模板命令无需构造执行后端或加载项目 DSL 插件。确保全局调试参数不会吞掉同名模板选项，保留这些参数名。普通命令沿用原启动路径。
- 项目系统只处理文件、配置和元数据。以可注入的内置资源读取器、用户根目录、包来源适配器隔离环境。无须调用解释器、运行外部程序或引用 App。
- 内置模板建议作为 CLI 程序集资源打包，显式保留逻辑相对路径，包括点文件。构建时从清单生成资源索引，检测漏包和重名。用户模板来自只读快照，两种来源共用校验、渲染和输出逻辑。
- 既有 [程序集边界](../../Docs/DEVELOPMENT_WORKFLOW.md#41-程序集边界与宿主模块迁移后) 保持不变。HTTP 传输、语言值转换和模块装配分开，见第 5 节。

## 3. 模板作者契约 v1

### 3.1 单模板目录

```text
console/
  o8template.json
  content/
    o8package.json
    README.md
    .gitignore
    .old8env
    .old8env.development
    .old8env.production
    src/main.old8
    src/calculator.old8
    tests/test_main.old8
    fragments/main-with-tests.old8
    fragments/testing.md
```

仅清单列出的文件可以输出。清单自身、未引用的片段和作者的本地配置不会被复制到项目。以下示例完整描述控制台的文件选择。

```json
{
  "schemaVersion": 1,
  "name": "Console Application",
  "shortName": "console",
  "description": "创建 Old8Lang 控制台项目",
  "parameters": {
    "tests": { "type": "bool", "default": false, "description": "加入单元测试" }
  },
  "directories": ["dll"],
  "files": [
    { "source": "o8package.json", "target": "o8package.json", "mode": "project" },
    { "source": "README.md", "target": "README.md", "mode": "text" },
    { "source": ".gitignore", "target": ".gitignore" },
    { "source": ".old8env", "target": ".old8env" },
    { "source": ".old8env.development", "target": ".old8env.development" },
    { "source": ".old8env.production", "target": ".old8env.production" },
    { "source": "src/main.old8", "target": "src/main.old8", "when": "!tests" },
    { "source": "fragments/main-with-tests.old8", "target": "src/main.old8", "when": "tests" },
    { "source": "src/calculator.old8", "target": "src/calculator.old8", "when": "tests" },
    { "source": "tests/test_main.old8", "target": "tests/test_main.old8", "when": "tests" },
    { "source": "fragments/testing.md", "target": "README.md", "mode": "append", "when": "tests" }
  ],
  "scripts": [
    { "name": "test", "command": "run tests/test_main.old8", "when": "tests" }
  ]
}
```

### 3.2 解析与输出规则

| 元素 | 规则 |
|---|---|
| `schemaVersion` | 必填整数。仅接受 1，未知主版本提示升级 CLI，拒绝重复 JSON 键、未知字段与缺失资源 |
| `shortName` | 小写 ASCII 字母开头，后续字母、数字或连字符，最多 48 字符。拒绝 list、install、uninstall、update、help |
| `parameters` | 布尔、带上下限的整数、限定候选值的字符串。默认值必须符合类型。布尔选项如 `--tests` 仅表示开启，整数按十进制解析 |
| `when` | 仅布尔参数名或前缀 `!`，缺省为真。未知名称报错，不解析表达式或运行脚本 |
| `files` | `source` 相对 content，`target` 相对项目根，均为静态路径。先筛选再检查路径冲突 |
| `mode` | 默认 copy 原样复制。text 渲染 UTF-8 文本。append 按清单顺序追加到已选文本文件。project 读取合法 JSON 并用 ProjectConfig 写回 |
| `scripts` | 合并到基础配置的 scripts，重名报错。只支持 RunCommand 已有命令。内置脚本用固定的相对文件路径 |
| `directories` | 允许声明空目录，父目录自动创建。与同名文件不得冲突 |

参数替换仅发生在 text 和 append 的内容，使用 `{{ProjectName}}`、`{{Version}}` 和 `{{param.port}}` 一类精确标记。一次扫描、区分大小写、未知标记报错，替换结果不再递归解释。需要保留其他模板语法的文件使用 copy。禁止从系统环境或密钥文件隐式插值。

project 模式必须恰好生成根目录的 `o8package.json`。按现有 ProjectConfig 模型设置项目名和版本，合并已选脚本，用序列化器处理转义。基础配置不预置可选的 test。首版只接受可由现有模型无损保存的字段。检查 main 位于项目内且存在，内置脚本引用的入口均要存在。保留 init 自定义名称、版本、作者、描述、许可证和入口，名称等自由文本不直接拼入脚本源代码。

### 3.3 生成事务

1. 读取目录快照，按短名定位模板，校验版本和参数，不访问网络。
2. 解析目标绝对路径。源文件、目标文件、包内目录均禁止绝对路径、驱动器、UNC、父级回退、空段和链接跳转。对分隔符、大小写及 Unicode 规范化后的重名做跨平台校验。
3. 计算全部目录、文件、追加片段与配置，校验失败时输出模板名、字段或相对路径，不产生半成品。
4. 新目录用同一文件系统的唯一暂存目录写入，提交前复查父路径与冲突，使用不覆盖的目录移动。清理时只删除本次创建的临时资源。
5. 已有空目录和兼容 init 不替换目录本身。按文件独占创建并记录新增路径，出错时只撤销仍属于本次写入的文件。进程崩溃可能留下部分文件，保留恢复记录并提示用户，不能宣称整目录原子提交。
6. 成功后输出实际路径、已启用选项和可执行的下一步命令。生成不运行脚本、不安装依赖、不启动服务、不初始化版本库。

## 4. 模板安装与版本管理

### 4.1 包与目录

一个包统一版本，包含一个或多个模板。模板短名用于创建，包 ID 用于更新与卸载。安装目录应含根清单 `o8templates.json`，示例如下。

```json
{
  "schemaVersion": 1,
  "packageId": "Company.Templates",
  "version": "1.2.0",
  "author": "Company",
  "templates": ["templates/company-console", "templates/company-webapi"]
}
```

每个子目录包含 `o8template.json` 和 `content/`。同一包内的所有模板一起校验、一起切换版本。ID 限制为点分的字母数字与连字符段，拒绝空段、路径和设备名。首版使用稳定的三段数字版本，按数值比较。

```text
~/.old8lang/
  config.json                       # 复用现有仓库配置
  packages/                         # 保持原依赖缓存
  templates/
    registry.json                   # 活动版本与来源
    packages/company.templates/1.2.0/
    staging/
    store.lock
```

索引记录格式版本、包 ID、版本、来源类别、脱敏仓库地址、内容摘要和短名列表，不保存 API Key。索引按用户隔离，可注入临时路径测试。索引损坏时保留原件，继续提供内置模板，提示重新验证已安装快照。不得扫描任意目录后自动激活。

### 4.2 安装流程与失败处理

1. `./`、`../`、绝对路径及平台对应写法按本地目录处理。其余解析为包名和可选精确版本。路径不存在时不回退到网络搜索。
2. 本地目录复制快照，禁止符号链接、重解析点和特殊文件。远程先下载原始归档到隔离目录，检查来源、包 ID、版本、完整性和发布者信任，再受限解包。
3. 预检压缩条目和实际写入量。建议初始上限为单包 1,000 文件、单文件 5 MiB、解压总量 25 MiB，超限解释原因。拒绝路径越界、重名、链接、嵌套自动解压和非声明式安装钩子。
4. 校验整包清单、参数默认值、各源文件和保留名。持写锁重新检查活动索引，将快照提交到版本目录，最后用原子替换更新索引。读取者固定当前快照直到生成结束，再清理不再被使用的旧版本。
5. 相同 ID、版本和摘要重复安装成功且不改写。相同 ID、版本但内容不同则拒绝，提示提高版本。不同包短名冲突或同 ID 来源变化时拒绝，明确提示冲突来源。
6. 精确版本安装允许显式回退。无版本安装与 update 只选更新的稳定版。一次更新多个包时每包独立提交，任一失败整体退出 1 并列出保留版本。卸载先撤销索引，再清理属于该包的快照。不会追踪或修改已经创建的项目。

### 4.3 远程分发需要先验证的假设

[GlobalPackageConfig](../../Old8Lang.ProjectSystem/GlobalPackageConfig.cs) 可解析全局源与环境变量。用户级安装建议按显式 `--registry`、`OLD8LANG_REGISTRY`、全局配置、官方默认源选取，刻意忽略当前项目源，避免工作目录改变全局安装来源。凭据仅发给已配置且匹配的源，不跨域转发。更新固定原始源。

[PackageService](../../apps/Old8Lang.App/Services/PackageService.cs) 的安装入口会调用常规包安装器。单独存在签名验证方法不能证明下载路径已验证签名。远程功能上线前须用隔离仓库回答以下问题。

| 待验证点 | 通过条件 | 未通过时的处理 |
|---|---|---|
| 纯内容归档 | 不含可执行入口的模板包能打包、发布、查询并下载 | 为包工具及服务端设计模板类型，独立评审，禁止填充假入口 |
| 验证时机 | 可以在解包前获得原始字节、摘要和签名 | 增补只下载接口，不直接调用普通项目安装器 |
| 发布者信任 | 签名覆盖原始包，证书链或预配指纹与允许的发布者匹配 | 拒绝激活，不以包自带证书作为信任依据 |
| 类型隔离 | 模板不会被普通依赖恢复流程加载，普通库不会被当作模板安装 | 补充双向类型检查和回归测试 |

远程协议尚未核实时维持本地安装。若需新增归档元数据，推荐由外层包声明模板类型，包内仍使用同一份 `o8templates.json`，两处 ID 和版本必须一致。模板包含可执行源码，安装和生成不会调用这些源码，用户运行生成项目之前应能查看来源与内容。

## 5. WebAPI

### 5.1 服务端选型与依赖

首选用 Kestrel 验证 HTTP 传输和停机，用独立的可选服务端组件隔离 ASP.NET Core 依赖。优先复用现有 NetLib 的模块入口，不改动原有五种客户端。若发布版 CLI 在没有 ASP.NET Core 共享框架的机器上无法独立运行控制台，优先解决宿主隔离。轻量备选为基于 HttpListener 的适配器，须在目标平台验证绑定权限、请求取消、停机和错误处理。避免自行解析 TCP 上的 HTTP 协议。

| 组件 | 职责 |
|---|---|
| `libs/Old8Lang.NetLib` | 定义服务端门面、传输无关请求及响应，维持客户端兼容 |
| 可选 `Old8Lang.NetLib.Server` | Kestrel 生命周期、路由匹配、请求体限制和取消，面向纯 CLR 数据 |
| `Old8Lang.Modules.Official` | 扩展现有 Net 描述符，适配请求、返回值与语言回调 |
| `Old8Lang.Hosting` 和 App | 在宿主组合根选择可用服务，负责释放和 Ctrl+C 信号 |
| `Old8Lang.Runtime` 及目标后端 | 先验证现有函数调用契约，确有缺口再补最小接口。Runtime 不引用 NetLib 或后端 |

避免在普通 CLI 中无条件引入 Web 框架引用。原型先比较随发布包分发独立服务组件和使用平台自带监听器两种产物，测量发布体积、冷启动及依赖缺失行为。若必须另装运行时，帮助和创建前检查应给出明确提示，不能生成一个无说明且无法启动的项目。稳定版目标是安装官方完整 CLI 后离线可运行。

### 5.2 生成内容与路由

```text
HelloApi/
  src/main.old8                     # 读取端口、注册路由、启动服务
  src/services/hello.old8           # 纯业务函数，不监听端口
  tests/test_main.old8              # 仅 --tests
  requests.http                     # 可复制的 HTTP 请求
  o8package.json
  .old8env
  .old8env.development
  .old8env.production
  .gitignore
  README.md
```

仅有四条示例路由时集中在 main，暂不增加控制器、依赖注入和多层目录。以下为拟议调用形态，尚无对应服务端实现。示例省略端口读取和业务模块导入，正式模板必须使用配置及共享服务函数。

```old8
import "Net"

app <- Net.WebApiServer()
app.Get("/", (request) -> { return "Hello, Old8Lang!" })
app.Get("/health", (request) -> { return {"status": "ok"} })
app.Get("/api/hello", (request) -> { return {"message": "Hello, Old8Lang!"} })
app.Post("/api/echo", (request) -> { return request.Json() })
app.Run("127.0.0.1", 8080)
```

- 首版只需精确路径、GET、POST、请求方法和路径、JSON 正文、阻塞式 Run 与可重复的 Stop。启动前拒绝重复的同方法同路径注册，启动后冻结路由。查询串不参与路径匹配。
- `--port` 将默认值写入 `.old8env` 的 `OLD8_WEB_PORT`，示例请求同步更新。按[环境变量优先级](../../Docs/ENVIRONMENT_GUIDE.md#环境变量加载优先级)依次覆盖，运行时用 `GetEnv` 获取并校验。不要依赖当前未加载的 `.old8env.local`。缺省 8080，非法值或占用时明确报错并非零退出，不默默切换端口。
- 项目脚本启动解释模式，development 和 production 都显式指定 interpreter。不给 WebAPI 套用老模板的生产 IL 默认值。运行时覆盖端口后，README 提示同步修改 requests.http 中的地址变量。
- 后续再加入路径参数、查询和请求头便捷访问、显式响应类型、其他 HTTP 方法、流式返回及中间件。首版 echo 只接受 JSON 对象，避免字符串返回被自动映射为纯文本。

### 5.3 请求与响应契约

| 条件 | HTTP 结果 |
|---|---|
| GET / | 200，text/plain，UTF-8 欢迎文本 |
| GET /health、GET /api/hello | 200，application/json，正文见需求 |
| POST /api/echo，合法 JSON 对象 | 200，application/json，保留字段与嵌套值 |
| 回调返回字典或数组、字符串、null | 依次为 200 JSON、200 文本、204 空正文 |
| 路径不存在、方法不匹配 | 404、405，后者给出 Allow |
| echo 空正文、无效 JSON 或非对象 | 400 |
| 非 JSON 媒体类型、超过首版 1 MiB 请求体上限 | 415、413 |
| 队列已满或服务停止接收 | 503，未进入脚本 |
| 脚本异常、循环引用、无法序列化的结果 | 500，客户端仅见通用错误，下一次请求可继续成功 |

内容类型允许合法 charset。限制应覆盖没有 Content-Length 的请求。请求对象只保留当次请求的必要数据，禁止将网络连接和 CLR 宿主对象直接暴露给脚本。复杂值转换覆盖嵌套数组、字典、布尔、数字和 null，设置深度上限并检查循环。

### 5.4 回调执行与生命周期

首要原型是证明语言能注册函数，在 Run 阻塞期间仍能执行该函数，并且回调完成后一次性返回结果。

1. 注册时捕获当前宿主的函数值、闭包和模块目录。不可使用进程全局默认模块表代替。服务实例持有注册信息，Stop 后释放。
2. 网络线程异步读取并限制请求体，创建独立请求快照和完成信号，加入有界队列。可先取 64 个待处理请求作为实验值，实测后调整。
3. 解释器拥有者线程在 Run 中消费队列，进入新的请求调用帧，调用一个处理函数，转换返回值，并在 finally 中恢复执行状态。网络线程不能直接并发进入同一解释器。不能在拥有者线程上单纯等待服务器结束，否则回调无机会执行。
4. 每个请求仅完成一次。客户端断开时取消未执行的任务。脚本显式捕获的可变外层状态仍可跨请求共享，普通请求参数和局部变量不得泄漏。用户代码无限循环无法仅靠网络超时中断，首版文档须说明这一限制。
5. Ctrl+C 或 Stop 先停止接收，然后取消队列中的等待项，等待正在执行的回调退出并释放监听器。回调内发起 Stop 时只发信号，不等待自身完成。启动失败也必须释放资源。

若现有后端无法安全重入，先验证由宿主驱动的事件循环。验证通过前不将原始 Kestrel 委托直接暴露给 Old8Lang，不声明支持多线程脚本、IL 或 VM。

## 6. 测试模板如何避免误报成功

旧 init 的 library 分支保留测试入口，直接导入 src/index.old8 的示例导出并断言结果。新建 library 默认不生成测试。控制台示例业务函数从 `src/calculator.old8` 导出。WebAPI 测试导入 `src/services/hello.old8`，验证消息生成逻辑，不导入会启动监听的 main。按现有项目导入规则实测相对路径以及不同工作目录。真实 HTTP 请求由仓库集成测试覆盖。

下面的最小用例已在现有 Release 解释模式做过验证。交付版把算术表达式换成对项目业务函数的调用，且加入一个边界输入。

```old8
TestRunner.Clear()
TestRunner.Describe("calculator", () -> {
    TestRunner.It("add", () -> { Assert.Equal(2, 1 + 1) })
})
results <- TestRunner.RunAll()
TestRunner.PrintSummary(results)
stats <- TestRunner.GetStatistics(results)
Assert.Greater(stats["total"], 0)
Assert.Equal(0, stats["failed"])
```

Runner 会汇总用例内部的异常，因此打印摘要后仍须检查统计值。第一条断言拦住一个用例也没注册的情况，第二条把失败传播给 CLI。不要捕获并吞掉最后两条断言。
