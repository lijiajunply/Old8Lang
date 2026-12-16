# 原生模板执行清单

[阶段依赖](plan.md) · [验收条件](spec.md) · [实测记录](test.md)

截至 2026-12-15 已完成 P0–P7 全部交付项（含 P4 远程模板包下载、类型隔离、签名与发布者信任校验及原源更新能力），AC01–AC08 全部通过。

## P0 调研和原型

- [x] 核对 init、run、项目环境、包服务与 Net 导出。
- [x] 用现有 Release 验证单次断言和 TestRunner 三种结果的退出码。
- [x] 确认只设计 Old8Lang 原生命令入口，记录需求与验证矩阵。
- [x] 补齐交互 init、library、已有目录与自定义 main 的基线快照与回归保护。
- [x] 验证纯模板包与远程仓库协议边界（核实 `Old8Lang.PackageManager.Core 1.2.0` 仅识别 `o8package.json`/`package.json` 且 `RemotePackageSource` 无签名下载端点，按设计 §4.3 保留本地安装，不填充假入口）。
- [x] 验证解释器回调重入、异常恢复和零 ASP.NET Core 依赖的 `HttpListener` 传输方案。

## P1 模板核心

- [x] 实现清单版本、参数、条件、脚本和文件规则严格校验（`TemplateValidator`）。
- [x] 建立内置资源索引（`BuiltInTemplateRegistry` + `EmbeddedResource`），验证点文件、空目录及发布包可用性。
- [x] 完成文件规划、暂存、冲突报告、提交与中断清理（`TemplatePlanner`、`TemplateWriter`）。
- [x] 接入 `new`、`list`、`help` 和全局帮助，提前分派并隔离所在项目的 DSL 插件加载。
- [x] 完成 G1、G2。

## P2 项目模板

- [x] 抽取配置工厂（`ProjectConfigFactory`），统一脚本、主入口、环境和 README 生成。
- [x] 完成 `console` 两种输出及真实业务测试，验证修改业务后失败与零用例失败。
- [x] 完成 `library` 模板和 `build` 脚本，保留 `init` 原有交互、别名与已有文件保护。
- [x] 验证自定义入口与测试导入路径、已有文件保护，完成 G3。

## P3 本地安装

- [x] 实现包清单（`o8templates.json`）、目录快照、多模板发现和短名冲突检查。
- [x] 实现锁（`store.lock`）、版本索引（`registry.json`）、幂等安装、失败恢复和按包卸载（`TemplateStore`）。
- [x] 连续验证安装、删除原目录、离线创建、升级、卸载、运行已有项目与坏索引保护，完成 G4。

## P4 远程安装（已完成，协同升级 Old8Lang.PackageManager）

- [x] 升级 `Old8Lang.PackageManager`（Core 1.3.0 + Server）：归档格式支持纯模板包（`o8templates.json`）与 `PackageType` 类型隔离、新增 `GET /v3/package/{id}/{version}/signature` 签名下载端点、`DownloadPackageToFileAsync` 隔离只下载接口、同源重定向防护及 `VerifySignatureWithTrustAsync` 发布者信任校验。
- [x] 实现解析稳定版、精确版本、隔离下载、完整性/签名/信任校验、受限解包（流式计数防 ZIP 炸弹、禁止符号链接与越界）和缓存隔离（`TemplateStore.InstallRemoteArchive`、`TemplatePackageService`）。
- [x] 实现原源更新、精确回退、批量独立提交与结果汇总、同源凭据隔离与脱敏，以及 `old8lang publish` 发布纯模板包，完成 G5。

## P5–P6 WebAPI

- [x] 确定服务组件边界（`Old8Lang.NetLib/WebApiHttpServer.cs` 纯 CLR 零 Web 框架依赖 + `Old8Lang.Modules.Official/WebApiServerBinding.cs` 语言绑定），保持现有 Net 客户端与普通 CLI 发布兼容。
- [x] 实现请求和返回值转换、路由、有界队列、回调异常恢复、循环引用检测和停止释放。
- [x] 通过组合根注册 `Net.WebApiServer`，补库级用例、端到端用例与架构边界测试。
- [x] 增加 `webapi` 模板、`OLD8_WEB_PORT` 端口配置、`requests.http`、可选业务测试与解释模式环境。
- [x] 真实 HTTP 请求验证、端口覆盖、同端口重启和模式差异记录，完成 G6。

## P7 每次发布

- [x] 完成 G7，核对发布产物（`runtimeconfig.json` 仅依赖 `Microsoft.NETCore.App`）、帮助、CLI/API/环境文档、CHANGELOG 与模式矩阵。
- [x] 将命令、版本、发现数、结果与未覆盖项写入 `test.md`。
- [x] 按已通过的 AC 编号（AC01–AC08）公开完整功能（含本地与远程模板包安装、更新与回退）。
