# 计划

## 阶段 1：基线取证（已完成）

- `dotnet build Old8Lang.sln` → 0 错误（2026-11-28）
- 程序集 22 个，与 `AGENTS.md`/`ARCHITECTURE.md` 数量一致
- 已知硬伤：`ARCHITECTURE.md`、`TESTING_GUIDE.md` 仍写旧测试目录；`PERFORMANCE_GUIDE.md` 引用 3 个不存在的文件；`MODE_SUPPORT.md` 引用 2 个不存在的 change 报告

## 阶段 2：分文档核查（并行）

按领域分组，只读审计，输出「文档位置 | 实际情况 | 证据 | 建议改法」：

1. `ARCHITECTURE.md` + `DEVELOPMENT_WORKFLOW.md`
2. `CLI_GUIDE.md` + `ENVIRONMENT_GUIDE.md`
3. `API_REFERENCE.md` + `API_Mode_Comparison.md`
4. `LANGUAGE_FEATURES.md` + `FAQ.md`
5. `ADVANCED_TOPICS.md`
6. `PERFORMANCE_GUIDE.md` + `DEVELOPER_TOOLS.md`
7. `MODE_SUPPORT.md` + `README.md` + `ROADMAP.md` + `CHANGELOG.md`
8. `Old8Lang_Grammar.md` + `Old8Lang.ebnf`

## 阶段 3：应用修正

逐条审核证据后修改；有争议的条目先记录不改。

## 阶段 4：验证

- 链接/锚点可达性
- `dotnet build` 复验
- 文档示例命令抽验（`-f`/`-il`/`-vm`/`-s` 各一条）

## 回滚

改动前已备份到 `backups/Docs-before-sync-2026-11-28/`，且全部文档在 git 中。
