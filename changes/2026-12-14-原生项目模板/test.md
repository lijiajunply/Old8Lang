# 验证记录与测试计划

[需求编号](spec.md) · [技术设计](design.md) · [进度](task.md)

## 1. 已验证的现状 · 2026-12-14

使用工作区已有的 `apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll`，在仓库外创建临时用户项目，通过 `dotnet <绝对 DLL 路径> <参数>` 调用。以下仅为既有 CLI 的行为抽样，未重新构建，不能据此证明当前源码或新模板已通过验收。临时项目已清理。

| 参数和操作 | 观察结果 |
|---|---|
| `init -y` | 退出 0，生成 src/main.old8、tests/test_main.old8、项目配置等文件 |
| `run start` | development / interpreter，输出 Hello, Old8Lang!、项目名和版本，退出 0 |
| `run test`，保留原始文件 | 打印所有测试通过，退出 0，文件内没有断言 |
| 临时项目测试入口换成 `Assert.Equal(2, 1 + 1)`，执行 `run test` | 退出 0 |
| 将期望值改成 3，执行 `run test` | ASSERTION_ERROR，退出 1 |
| [设计 §6](design.md#6-测试模板如何避免误报成功) 中的统计检查，执行 `run test` | 总数 1，通过 1，失败 0，退出 0 |
| 同一用例期望改为 3 | 总数 1，通过 0，失败 1，最终断言失败，退出 1 |
| 移除 Describe 注册，保留统计检查 | 总数 0，通过 0，失败 0，总数断言失败，退出 1 |

未实测正式模板中的跨文件业务调用、IL/VM、安装器、远程签名链或 HTTP 回调。本次仅编写方案，无新增产品代码，不运行全套产品回归。

## 2. 实施后的测试矩阵（全部待执行）

测试默认在隔离的用户目录、项目目录和仓库替身中运行。安装与卸载前后对当前项目文件、全局仓库配置和普通依赖缓存做摘要比对。不得向公共仓库发布测试包或使用用户真实凭据。

| 组别 | 正常路径 | 失败及边界 | 断言 |
|---|---|---|---|
| G1 命令与分派 | list、帮助、参数换序、四种 -n/-o 组合、中文名及含空格父目录 | 未知短名、缺值、重复项、非法名称、所在项目有无效 DSL 插件 | 帮助不写盘，错误返回 1，模板命令不加载插件，普通命令保持原行为 |
| G2 清单与写入 | copy、text、append、project、条件分支、点文件及空 dll 目录 | 未知字段、非法 when、源缺失、绝对路径、父级回退、链接、归一化重名、只读目标、提交冲突 | 输出清单准确，无越界写入，旧文件摘要不变，临时资源可清理 |
| G3 官方项目 | console 有无测试、library、init 的默认与自定义入口，实际执行 start/test/build | 故意改坏业务函数、移除全部用例、已有 README 和环境文件 | 文件树、配置、脚本和说明一致，无测试时无 test 键，失败与零用例均非零退出 |
| G4 本地包 | 安装双模板包、重复安装、移除源后离线创建、升级、卸载 | 内置短名冲突、包内第二项无效、同版本不同摘要、写入中断、坏索引 | 整包提交，旧版本可用，无幽灵条目，不影响已生成项目 |
| G5 远程包 | 最新稳定版、精确版本、原源升级、显式回退、批量更新 | 断网、错误身份、签名缺失或不可信、摘要不符、解压超限、跨源跳转、部分更新失败 | 激活前验证，失败保留原版，凭据不得出现在日志和索引 |
| G6 WebAPI | 生成项目，先 test 再 start，对四条路由发真实请求，验证端口覆盖和 Ctrl+C | 端口 0、65536、占用，400/404/405/413/415/500/503，客户端断开、队列满、回调抛错 | 比对 JSON 结构、状态码、媒体类型和 Allow，错误后下一次请求成功，退出后端口可重新绑定 |
| G7 兼容与发布 | 发布产物在干净环境离线创建，验证 init、普通 install、Net 客户端及架构边界 | 缺少 Web 组件、未知模板格式、不同工作目录、不同操作系统 | 普通项目运行不受影响，未支持能力明确报错，帮助与实测一致 |

### G6 的进程测试细节

- 服务端库测试可请求系统分配临时端口，模板 CLI 仍拒绝用户传入端口 0。CLI 场景在隔离环境选择可用端口，检测占用并对测试基础设施的竞争做有限重试。
- 等待明确的监听成功信号和健康请求，设置总截止时间，不用固定休眠推断就绪。每个用例在 finally 中回收进程和临时文件，失败时保留脱敏标准输出与错误输出。
- 异常、取消、停止和并发场景用可控测试处理器触发，无需把故障路由放进正式模板。用不同请求标识验证响应无串扰。并发与性能用例按仓库要求进入 Performance 档。
- 真实外部环境或凭据依赖标为 EnvironmentRequired。默认档用本地替身覆盖确定性行为，单独记录依赖外部服务的实测结果。

## 3. 测试归属和命令

按 [TESTING_GUIDE §1–§4](../../Docs/TESTING_GUIDE.md) 分配。CLI、项目系统、模板安装和跨进程测试放 Integration，服务端 CLR 能力放 Libraries，语言绑定放 Conformance，后端机制放 Backends。产品模板位于 templates，独立测试语料按用途放 tests/TestFiles，跨模式入口及资源登记到 Conformance/manifest.json。新增模块 API 同步 tests/Catalog/api-catalog.json 和对应场景。

对新增语言侧示例按语法、解释、IL、VM 顺序验证，前一级失败先定位。WebAPI 首版只承诺解释模式，其他模式单列实测结果和限制。长驻服务由测试宿主控制生命周期。改装配或作用域后运行架构测试。

```bash
dotnet build Old8Lang.slnx
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj
dotnet test tests/Old8Lang.Tests.Libraries/Old8Lang.Tests.Libraries.csproj
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
python3 tests/Tools/run_tests.py --profile performance --gate strict
```

## 4. 后续记录格式

按日期追加提交版本、操作系统、CLI 和运行时版本、命令、测试组、发现数、通过数、失败与跳过原因、复现步骤、对应 AC 和是否允许交付。未执行与已通过分开记录。与本任务无关的失败登记到 changes/Todo.md。
