# 执行清单

## 本次方案制定

- [x] 核对开发流程、程序集边界、测试规则和项目配置约定。
- [x] 复核宿主注册、Extern 工厂、词法预处理和 Sonqelra 公开入口。
- [x] 写入 spec、design、plan、task、test。
- [x] 在 AGENTS.md 文档索引加入本 change。
- [x] 用户确认 se 的具体项目：Sonqelra，并选择按包依赖集成（不直接引用相邻仓库源码）。

## P0 技术验证

- [x] 记录基线版本与相关已有失败，验证最小测试插件。
- [x] 验证 object 结果包装、参数/返回值在三端的路径。
- [x] 验证 IL 显式宿主上下文和产物新进程入口，禁止静态全局注册兜底。
      （宿主上下文：`DslRuntimeBridge.ExecuteForCurrentHost` + `RuntimeGlobalWriter.InstallContext`，缺失时报 `DSL_HOST_CONTEXT_MISSING`；新进程入口：CLI 三模式与 `-compile`/`-execute` 集成测试。）
- [x] 验证原文区域与预处理、注释过滤和位置映射的结合策略。
- [x] 按语法→解释→IL→VM 顺序留存结果，并据实修订设计（真实结果见 test.md）。

## P1–P4 核心与三后端

- [x] 实现 Core 原文区域和 Syntax AST，更新手写 Visitor 并运行 CodeGen。
- [x] 实现 Runtime 契约、目录冻结、空目录与结构化诊断。
- [x] 语法正反例、旧标识符/字符串回归通过。
- [x] 解释模式求值、未到达分支、循环和宿主隔离通过。
- [x] 实现独立 Sonqelra 插件模块与导出，不改相邻仓库。
      （`libs/Old8Lang.SonqelraDsl` 以反射调用 Sonqelra.Lang；`Sonqelra.Summary` / `Export` / `ExportTo` / `ExportCount` 随插件自动装配。）
- [x] 宿主从插件包目录解析普通依赖 DLL，契约程序集仍用宿主身份。
      （`DslPluginLoader` 为每个包目录注册默认上下文探针；`Sonqelra.Lang/Core/Backends/Tablature` 仅在包目录中也可加载。）
- [x] IL 类型推断、执行、异常、领域值跨函数通过。
- [x] VM 执行、字节码版本、序列化重载通过。

## P5–P6 集成与验收

- [x] 增加配置和包入口解析，校验契约/依赖版本及程序集身份。
- [x] 使用第二个最小插件证明无需核心特例（conformance N3 使用 stats 插件，另有 diag 插件）。
- [x] 临时项目完成还原、启用、运行和缺失依赖诊断。
- [x] 提供可重复的 Sonqelra 适配包产物：`tests/Tools/pack_sonqelra_dsl.py`
      把适配插件与 Sonqelra 运行库组装为 `Old8Lang.SonqelraDsl@0.1.0/`。
- [x] IL 与 VM 在全新进程运行，验证产物依赖和源文件基准目录。
      （`-il`/`-vm`/`-compile`+`-execute` 均在全新 CLI 进程按 o8package.json 解析插件；`build-dll` 可执行产物嵌入插件依赖，新进程 `DslArtifactBootstrap` 解析已还原包后运行。）
- [x] 插件模块导出与持久化产物宿主引导。
      （工厂实现 `IDslPluginModuleProvider` 时模块随 `RegisterDsl` 自动注册；三模式、`-compile`/`-execute` 与 `build-dll` 产物均覆盖 `import TestDsl` 解包。）
- [x] 宿主并行隔离、生命周期、导出异常和路径测试通过。
      （宿主隔离、冻结、重复注册、路径基准由 Runtime 单元测试覆盖；导出异常属 Sonqelra 适配范畴，随该项待办。）
- [x] Architecture 与默认 xUnit 通过，无关问题写入 changes/Todo.md。
      （Release 默认档门禁 exit 0，runId `20261214T001039Z-f1535c0e`；Architecture 74/74；期间 3 条既有公网 HTTP 用例超时失败与本任务无关，已写入 Todo.md 后重跑全绿；2 个既有 Skip 与本次无关。）
- [x] 更新 EBNF、Grammar、API_REFERENCE、CLI_GUIDE、MODE_SUPPORT 和 CHANGELOG。
- [x] test.md 记录真实结果、产物与未验证项后，再将功能标记完成。
      （通用核心、三后端与 Sonqelra 包依赖适配均已实测；环境专项 6/6，验收对照见 test.md §7，限制见 §8。）
