# 实施计划

| 阶段 | 交付 | 进入下一阶段的条件 |
|---|---|---|
| P0 可行性 | 在 CLI 用最少控件跑通 Run、Body、Click 和退出，验证语言值在数组及链式调用中保持身份 | 主线程正确，回调读写捕获值、抛错和关窗均能恢复或退出，无需改变语法 |
| P1 计数器 | 纯视图描述、State、基础控件、修饰符、按位置复用与事件释放 | [单文件示例](spec.md)可运行，连续刷新没有重复事件，普通 CLI 无显示器可用 |
| P2 表单 | 字符串绑定、TextField、Key、节点移动与卸载 | 中文输入、键盘导航和重排通过。若失败，保留计数器范围，暂缓发布表单 API |
| P3 模板与发行 | 内置 gui 模板、IDE 创建、离线发布验证、文档与测试 | 从发布目录在空目录创建、测试、运行、关闭，验证各目标系统 |
| 后续 | 按需求增加 Toggle、列表、异步任务、窗口与打包，再分别评估 IL、VM | 每项独立补回调、生命周期和模式契约 |

P3 的计数器模板只依赖 P1，可与 P2 并行准备。若 P0 回调不可行，暂停模板注册，保留纯视图测试。若发布出现回归，可先撤回模板和桌面适配器注册，不影响其他模板。

## 模板文件契约

参考 [webapi 清单](../../templates/webapi/o8template.json)。新增 templates/gui/o8template.json，schemaVersion 为 1，shortName 为 gui，runtimeRequirement 提示需桌面环境、GUI 组件和解释模式。复用 -n、-o 和布尔参数 --tests，暂不增加平台或主题选项。

| content 下的相对路径 | 生成规则 |
|---|---|
| o8package.json | project 模式，main 指向 src/main.old8，framework 与 old8lang.runtime 均为 interpreter，start 为 run src/main.old8 |
| src/main.old8 | text 模式，导入 Gui 与 ./counter.old8，采用 spec 的计数器，窗口标题使用经过字符串转义的项目名 |
| src/counter.old8 | copy 模式，只定义 NextCount，不导入 Gui |
| tests/test_main.old8 | when 为 tests，导入计数逻辑，断言 0→1、1→2，同条件加入 test 脚本 run tests/test_main.old8 |
| README.md、.gitignore | 运行要求、命令、常见错误与忽略规则，测试说明按条件追加 |

验证生成器对项目名的转义支持。若无法安全插值，改为运行时从项目元数据取标题或限制模板允许的名称。模板不附带 DLL、C# 工程或平台专属路径。
