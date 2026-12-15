# {{ProjectName}}

{{Description}}

> 支持 Old8Lang **解释模式**（`-f`）、**IL 模式**（`-il`，`-c` 为等价别名）与**虚拟机模式**（`-vm`），默认仅绑定 `127.0.0.1`。

## 启动服务

默认运行模式由 `o8package.json` 中的 `old8lang.runtime` 决定（模板默认 `interpreter`）：

```bash
old8lang run start
```

显式选择执行后端：

```bash
old8lang run start-il
old8lang run start-vm
```

也可直接运行源码或通过脚本指定环境：

```bash
old8lang -f src/main.old8
old8lang -il src/main.old8
old8lang -vm src/main.old8
old8lang run dev
old8lang run dev-il
old8lang run dev-vm
old8lang run prod
old8lang run prod-il
old8lang run prod-vm
```

默认监听端口由 `.old8env` 中的 `OLD8_WEB_PORT` 指定（当前为 `{{param.port}}`）。可加载环境文件（`.old8env.<environment>`）、`o8package.json` 环境段或系统环境变量覆盖，系统环境变量优先级最高：

```bash
OLD8_WEB_PORT=9090 old8lang run start
old8lang -il src/main.old8 --env production
```

覆盖运行时端口后，如使用 `requests.http` 请同步调整文件中的请求地址端口。

## 示例请求

```bash
curl -i http://127.0.0.1:{{param.port}}/health
curl -i http://127.0.0.1:{{param.port}}/api/hello
curl -i -H 'Content-Type: application/json' -d '{"value":42}' http://127.0.0.1:{{param.port}}/api/echo
```

按 `Ctrl+C` 或调用 `Stop()` 可停止服务并释放端口。

## 限制说明

- 路由回调仅支持同步函数；请求在所选后端的拥有者线程中串行执行，不支持在单进程内并行执行脚本回调。
- 用户回调中的死循环无法仅靠网络超时自动中断。
- 请求体上限为 1 MiB，超限返回 `413`。

## License

{{License}}
