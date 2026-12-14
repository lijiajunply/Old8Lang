# {{ProjectName}}

{{Description}}

> 运行要求：本模板首版仅支持 Old8Lang **解释模式**（`interpreter`），默认仅绑定 `127.0.0.1`。

## 启动服务

```bash
old8lang run start
```

默认监听端口由 `.old8env` 中的 `OLD8_WEB_PORT` 指定（当前为 `{{param.port}}`）。可通过系统环境变量覆盖：

```bash
OLD8_WEB_PORT=9090 old8lang run start
```

覆盖运行时端口后，如使用 `requests.http` 请同步调整文件中的 `@baseUrl` 端口。

## 示例请求

```bash
curl -i http://127.0.0.1:{{param.port}}/health
curl -i http://127.0.0.1:{{param.port}}/api/hello
curl -i -H 'Content-Type: application/json' -d '{"value":42}' http://127.0.0.1:{{param.port}}/api/echo
```

按 `Ctrl+C` 可优雅停止服务并释放端口。

## 限制说明

- 请求在解释器拥有者线程中串行执行，不支持在单进程内并行执行脚本回调。
- 用户回调中的死循环无法仅靠网络超时自动中断。

## License

{{License}}
