# Old8Lang 原生项目模板方案

2026-12-14 · 方案评审稿 · 尚未实现

[技术设计](design.md) · [实施计划](plan.md) · [任务清单](task.md) · [验证记录](test.md)

## 1. 要解决的问题

开发者装好 Old8Lang 后，应能离线创建可运行的控制台项目，按需加入真正能发现错误的单元测试。创建 WebAPI 后，开发者应能用 Old8Lang 写路由、接收请求并返回 JSON。团队还应能把自己的项目结构作为一个包分发给其他人。

**入口只使用 `old8lang new` 命令族。** 内置模板随 CLI 交付，扩展模板通过 `old8lang new install` 安装。不提供 `dotnet new` 适配、NuGet 模板包或对 .NET SDK 模板引擎的依赖。仓库自身仍使用现有 .NET 构建与测试流程。

建议分两次交付功能。先把控制台、类库和模板安装做完整，再交付能够实际监听端口的 WebAPI。WebAPI 的回调原型可提前验证，以便尽早识别风险。

## 2. 用户操作与预期结果

以下均为拟议命令。示例从不同的空工作目录开始。

### 2.1 创建项目

```bash
old8lang new list
old8lang new console --help
old8lang new console -n HelloWorld
cd HelloWorld
old8lang run start
```

`HelloWorld/src/main.old8` 打印欢迎信息。目录中没有 `tests/`，项目配置中没有 `test` 脚本，README 只介绍实际存在的命令。

```bash
old8lang new console -n Calculator --tests -o ./examples/calculator
cd examples/calculator
old8lang run start
old8lang run test
```

项目名为 `Calculator`，输出目录精确为 `./examples/calculator`。主程序和测试调用同一个加法函数。把函数改成减法后，测试应报告失败并返回非零。

```bash
old8lang new webapi -n HelloApi --port 8080 --tests
cd HelloApi
old8lang run test
old8lang run start
```

测试可以在没有服务进程时运行。启动后，在另一个终端执行以下请求。

```bash
curl -i http://127.0.0.1:8080/health
curl -i http://127.0.0.1:8080/api/hello
curl -i -H 'Content-Type: application/json' -d '{"value":42}' http://127.0.0.1:8080/api/echo
```

依次得到 200 和 JSON 对象 `{"status":"ok"}`、`{"message":"Hello, Old8Lang!"}`、`{"value":42}`。Ctrl+C 后端口可再次绑定。

### 2.2 安装团队模板

```bash
old8lang new install ./company-templates
old8lang new list
old8lang new company-console --help
old8lang new company-console -n Billing
old8lang new uninstall Company.Templates
```

本地源按快照安装。删除原目录不影响已安装模板，卸载也不改变已生成的 Billing 项目。远程源的目标用法如下，依赖仓库兼容性验证。

```bash
old8lang new install Company.Templates
old8lang new install Company.Templates@1.2.0
old8lang new update Company.Templates
old8lang new update
```

## 3. 命令契约

| 命令 | 行为 |
|---|---|
| `new`、`new --help` | 显示用法、常见模板和安装示例，不写文件 |
| `new list` | 离线按短名排序，显示短名、描述、来源、包 ID、版本 |
| `new <短名> --help` | 显示公共参数、模板参数、默认值、示例和运行要求 |
| `new <短名> [-n 名称] [-o 目录] [模板参数]` | 创建一个项目，成功后打印目标路径与下一步命令 |
| `new install <目录或包名[@精确版本]>` | 安装一个模板包，可含多个模板，不要求当前目录有项目 |
| `new uninstall <包名>` | 移除该用户安装的整包模板，内置模板不可卸载 |
| `new update [包名]` | 从原始远程源更新，省略包名时逐包汇总，本地源提示重新安装 |

### 3.1 输出位置

| 输入 | 项目名 | 目标目录 |
|---|---|---|
| `new console` | 当前目录末段 | 当前目录，须为空 |
| `new console -n Demo` | Demo | `./Demo` |
| `new console -o ./apps/Demo` | Demo | `./apps/Demo` |
| `new console -n Demo -o ./apps/api` | Demo | `./apps/api`，不再追加 Demo |

- 名称是显示名和项目标识，不能携带路径。建议允许 Unicode 字母、数字、点、连字符和下划线，拒绝空名、纯点、末尾点及跨平台保留设备名。父目录可以包含空格。推导失败时提示显式传入 `-n`。
- `new` 仅写入新目录或已有空目录。已有项目、非空目录、符号链接目标及文件冲突均失败，不增加强制覆盖。允许在已有项目下显式指定新的空子目录，生成项目使用自己的配置。
- 选项可换序。未知短名、未知参数、缺值、重复传参、非法类型均返回 1，打印具体参数和可修复示例。成功与帮助返回 0。首版保持现有 CLI 的 0/1 约定。
- 管理子命令保留字不可注册为模板。短名忽略大小写，清单保留展示形式。内置模板优先，重名包整包拒绝，不静默改名。

### 3.2 内置模板

| 短名 | 入口 | 可选参数 | 运行目标 |
|---|---|---|---|
| `console` | `src/main.old8` | `--tests`，默认关闭 | 默认解释执行 |
| `library` | `src/index.old8` | 首版无附加参数 | 保留现有类库构建脚本，验证后发布 |
| `webapi` | `src/main.old8` | `--tests`、`--port 1..65535`，默认 8080 | 首版只承诺解释执行 |

控制台复用现有项目配置、欢迎输出、环境文件、忽略规则和 README。带测试时额外生成业务示例和测试入口。WebAPI 默认只绑定 IPv4 回环地址。运行时端口可通过 `OLD8_WEB_PORT` 覆盖，详见[设计 §5](design.md#5-webapi)。

### 3.3 兼容边界

- 保留已有 `init`、`init -y`、`init --template application|app|library` 及交互式入口，维持已有测试目录和脚本默认行为。旧的占位测试换成真实测试。新模板和安装能力只通过 `new` 暴露。
- `init` 继续支持在无项目配置的现有目录中初始化，保留已有文件。若既有文件导致无法生成一致项目，写入前报告冲突。旧命令的未知模板警告回退仅留在兼容层。
- `old8lang install` 仍是项目依赖管理。模板安装不改项目依赖、锁文件、项目脚本或已生成源码。
- 不迁移旧项目，不新增语言语法，不承诺首版提供并发脚本执行、认证、中间件、OpenAPI、模板市场或独立测试项目模板。

## 4. 验收标准

| 编号 | 可观察结果 | 测试组 |
|---|---|---|
| AC01 | 仅有发布版 CLI 且断网时能列出、创建和运行内置项目 | G1、G7 |
| AC02 | 参数和目录推导符合矩阵，错误和冲突不破坏已有文件 | G1、G2 |
| AC03 | 测试文件、脚本及 README 同步开关，测试覆盖实际业务函数，失败与零用例均非零退出 | G3 |
| AC04 | 旧 init、类库构建、普通依赖安装保持可用 | G3、G7 |
| AC05 | 本地多模板包可安装、离线生成、卸载，包冲突和中断不损坏旧版本 | G4 |
| AC06 | 远程安装支持指定版本、可信来源、升级与回退，项目内容不变 | G5 |
| AC07 | WebAPI 能真实响应请求、隔离错误、退出释放端口，普通控制台无需新增 Web 依赖 | G6、G7 |
| AC08 | 新 API 与实际模式支持有测试记录，CLI、API 和模式文档一致 | G7 |

未达到 AC06 时只发布已验证的本地安装能力并明确说明。未达到 AC07 时不在稳定版列表展示 WebAPI。
