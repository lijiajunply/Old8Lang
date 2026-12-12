# tests/Environment

显式环境依赖的准备与清理。默认档不读取本目录，也不要求 Docker 或公网。

- `compose.yaml`：MQTT (eclipse-mosquitto:2.0.20)、MySQL (8.4.4)、PostgreSQL (16.8-alpine)，
  固定宿主端口 18830 / 13306 / 15432，带健康检查。
- `mosquitto.conf`：容器内监听 1883，允许匿名，不持久化。
- `prepare.py`：只启动本轮 Compose project，写入 `tests/artifacts/environment/<runId>/env.json`
  的 ownership 记录；未知服务或缺 docker 时返回 3。
- `cleanup.py`：按 ownership 记录只清理本轮 Compose project；记录不匹配时拒绝清理。

用法：

```bash
python3 tests/Tools/run_tests.py --profile environment --environment mqtt,mysql,postgres --gate strict
python3 tests/Environment/cleanup.py --run-id <runId>
```

已有外部服务通过 `tests/Catalog/environment-contracts.json` 的入口声明；不要修改共享服务。
